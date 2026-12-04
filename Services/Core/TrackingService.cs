using Knowledge_Center_API.DataAccess;
using Knowledge_Center_API.Models.Seasons;
using Knowledge_Center_API.Models.Tracking;
using Knowledge_Center_API.Services.Validation;
using Npgsql;
using NpgsqlTypes;
using static Knowledge_Center_API.Services.Core.TrackingSummaryBuilder;

namespace Knowledge_Center_API.Services.Core
{
    /*
     * Tracking: focus timers and daily tick-offs on Knowledge Nodes, apart from
     * logs. Validation problems throw ArgumentException (400); asking for
     * something the timer's state doesn't allow throws InvalidOperationException
     * (409).
     */
    public class TrackingService
    {
        public static readonly HashSet<string> Statuses = new() { "Running", "Paused", "Completed", "Cancelled" };

        public const int DefaultPlannedMinutes = 25;
        public const int MaxPlannedMinutes = 240;
        public const int DefaultSummaryDays = 30;
        public const int DefaultSessionLimit = 100;
        public const int MaxSessionLimit = 500;

        private const int MaxSessionNoteLength = 500;
        private const int MaxCheckInNoteLength = 300;

        // Large enough to cover any season's sessions.
        private const int AllSessions = 100_000;

        private readonly Database _database;

        public TrackingService(Database database)
        {
            _database = database;
        }

        /* ===================== TIMER ===================== */

        public TrackingSession? GetOpenTimer()
        {
            var rows = _database.ExecuteQuery(TrackingQueries.GetOpenSession, null);
            return rows.Count == 0 ? null : ApplyLive(ConvertDBRowToSession(rows[0]), AppClock.Now);
        }

        // Returns null when the node doesn't exist.
        public TrackingSession? StartTimer(TrackingTimerStartDto dto)
        {
            FieldValidator.ValidateId(dto.NodeId, "Knowledge Node ID");
            int planned = dto.PlannedMinutes ?? DefaultPlannedMinutes;
            if (planned < 1 || planned > MaxPlannedMinutes)
                throw new ArgumentException($"Planned minutes must be between 1 and {MaxPlannedMinutes}.");
            FieldValidator.ValidateOptionalString(dto.Note, "Note", MaxSessionNoteLength);

            if (RequireTrackableNode(dto.NodeId) == null) return null;

            if (GetOpenTimer() != null)
                throw new InvalidOperationException("A timer is already running. Stop or cancel it first.");

            var parameters = new List<NpgsqlParameter>
            {
                NodeIdParam(dto.NodeId),
                new NpgsqlParameter("@PlannedMinutes", NpgsqlDbType.Integer) { Value = planned },
                new NpgsqlParameter("@Note", NpgsqlDbType.Varchar, MaxSessionNoteLength) { Value = NullIfBlank(dto.Note) },
                NowParam()
            };

            try
            {
                int id = _database.ExecuteScalar<int>(TrackingQueries.InsertSession, parameters);
                return GetSessionById(id);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw new InvalidOperationException("A timer is already running. Stop or cancel it first.");
            }
        }

        public TrackingSession PauseTimer()
        {
            var open = RequireOpenTimer();
            if (open.Status != "Running")
                throw new InvalidOperationException("The timer is already paused.");

            var parameters = new List<NpgsqlParameter> { SessionIdParam(open.SessionId), NowParam() };
            return Transition(TrackingQueries.PauseSession, parameters, open.SessionId);
        }

        public TrackingSession ResumeTimer()
        {
            var open = RequireOpenTimer();
            if (open.Status != "Paused")
                throw new InvalidOperationException("The timer isn't paused.");

            var parameters = new List<NpgsqlParameter>
            {
                SessionIdParam(open.SessionId),
                new NpgsqlParameter("@PausedSeconds", NpgsqlDbType.Integer)
                {
                    Value = TotalPausedSeconds(open.PausedSeconds, open.PausedAt, AppClock.Now)
                }
            };
            return Transition(TrackingQueries.ResumeSession, parameters, open.SessionId);
        }

        // Completes the open session, fixing its focused time. Optionally adds a
        // Tick on the node for today.
        public TrackingSession StopTimer(TrackingTimerStopDto? dto)
        {
            FieldValidator.ValidateOptionalString(dto?.Note, "Note", MaxSessionNoteLength);

            var open = RequireOpenTimer();
            string? note = dto?.Note != null ? NullIfBlankString(dto.Note) : open.Note;

            var session = Close(open, "Completed", note);

            if (dto?.CheckIn == true)
                InsertCheckIn(open.NodeId, AppClock.Today, null, open.SessionId);

            return session;
        }

        // Closes the open session without counting it.
        public TrackingSession CancelTimer()
        {
            var open = RequireOpenTimer();
            return Close(open, "Cancelled", open.Note);
        }

        private TrackingSession Close(TrackingSession open, string newStatus, string? note)
        {
            var now = AppClock.Now;
            var parameters = new List<NpgsqlParameter>
            {
                SessionIdParam(open.SessionId),
                new NpgsqlParameter("@NewStatus", NpgsqlDbType.Varchar, 20) { Value = newStatus },
                new NpgsqlParameter("@ExpectedStatus", NpgsqlDbType.Varchar, 20) { Value = open.Status },
                new NpgsqlParameter("@PausedSeconds", NpgsqlDbType.Integer) { Value = TotalPausedSeconds(open.PausedSeconds, open.PausedAt, now) },
                new NpgsqlParameter("@FocusedSeconds", NpgsqlDbType.Integer) { Value = FocusedSeconds(open.StartedAt, open.PausedSeconds, open.PausedAt, now) },
                new NpgsqlParameter("@Note", NpgsqlDbType.Varchar, MaxSessionNoteLength) { Value = (object?)note ?? DBNull.Value },
                new NpgsqlParameter("@Now", NpgsqlDbType.Timestamp) { Value = now }
            };
            return Transition(TrackingQueries.CloseSession, parameters, open.SessionId);
        }

        private TrackingSession Transition(string sql, List<NpgsqlParameter> parameters, int sessionId)
        {
            if (_database.ExecuteNonQuery(sql, parameters) == 0)
                throw new InvalidOperationException("The timer changed in the meantime. Reload and try again.");

            return GetSessionById(sessionId)!;
        }

        private TrackingSession RequireOpenTimer() =>
            GetOpenTimer() ?? throw new InvalidOperationException("No timer is running.");

        /* ===================== SESSIONS ===================== */

        public TrackingSession? GetSessionById(int sessionId)
        {
            FieldValidator.ValidateId(sessionId, "Session ID");
            var rows = _database.ExecuteQuery(TrackingQueries.GetSessionById, new() { SessionIdParam(sessionId) });
            return rows.Count == 0 ? null : ApplyLive(ConvertDBRowToSession(rows[0]), AppClock.Now);
        }

        public List<TrackingSession> GetSessions(int? nodeId, DateTime? from, DateTime? to, string? status, int? limit)
        {
            if (nodeId.HasValue) FieldValidator.ValidateId(nodeId.Value, "Knowledge Node ID");
            if (status != null) FieldValidator.ValidateEnumValue(status, "Status", Statuses);
            if (from.HasValue && to.HasValue && to < from)
                throw new ArgumentException("'to' must not be before 'from'.");

            int take = limit ?? DefaultSessionLimit;
            if (take < 1 || take > MaxSessionLimit)
                throw new ArgumentException($"Limit must be between 1 and {MaxSessionLimit}.");

            return QuerySessions(nodeId, from, to, status, take);
        }

        // False when there's no such closed session. An open one throws: cancel it instead.
        // The Tick the timer made when it was saved goes with it (ON DELETE CASCADE).
        public bool DeleteSession(int sessionId)
        {
            var session = GetSessionById(sessionId);
            if (session == null) return false;

            if (IsOpen(session.Status))
                throw new InvalidOperationException("This timer is still open. Stop or cancel it instead.");

            return _database.ExecuteNonQuery(TrackingQueries.DeleteClosedSession, new() { SessionIdParam(sessionId) }) > 0;
        }

        /* ===================== CHECK-INS ===================== */

        // Adds a Tick on a node for a day (today by default); a node can be ticked
        // many times a day. Returns null when the node doesn't exist.
        public TrackingCheckIn? CheckIn(int nodeId, TrackingCheckInDto? dto)
        {
            FieldValidator.ValidateId(nodeId, "Knowledge Node ID");
            FieldValidator.ValidateOptionalString(dto?.Note, "Note", MaxCheckInNoteLength);

            DateOnly day = dto?.Day ?? AppClock.Today;
            if (day > AppClock.Today)
                throw new ArgumentException("A node can't be ticked off for a day that hasn't happened yet.");

            if (RequireTrackableNode(nodeId) == null) return null;

            int checkInId = InsertCheckIn(nodeId, day, NullIfBlankString(dto?.Note));
            return GetCheckIn(checkInId);
        }

        // Takes back the day's latest Tick. False when that day wasn't ticked.
        public bool RemoveCheckIn(int nodeId, DateOnly? day)
        {
            FieldValidator.ValidateId(nodeId, "Knowledge Node ID");

            var parameters = new List<NpgsqlParameter>
            {
                NodeIdParam(nodeId),
                new NpgsqlParameter("@Day", NpgsqlDbType.Date) { Value = day ?? AppClock.Today }
            };
            return _database.ExecuteNonQuery(TrackingQueries.DeleteLatestCheckIn, parameters) > 0;
        }

        public List<TrackingCheckIn> GetCheckIns(int? nodeId, DateOnly? from, DateOnly? to)
        {
            if (nodeId.HasValue) FieldValidator.ValidateId(nodeId.Value, "Knowledge Node ID");
            if (from.HasValue && to.HasValue && to < from)
                throw new ArgumentException("'to' must not be before 'from'.");

            return QueryCheckIns(nodeId, from, to);
        }

        // sessionId: the timer whose saving made this Tick; deleting that timer deletes it.
        private int InsertCheckIn(int nodeId, DateOnly day, string? note, int? sessionId = null)
        {
            var parameters = new List<NpgsqlParameter>
            {
                NodeIdParam(nodeId),
                new NpgsqlParameter("@SessionId", NpgsqlDbType.Integer) { Value = (object?)sessionId ?? DBNull.Value },
                new NpgsqlParameter("@Day", NpgsqlDbType.Date) { Value = day },
                new NpgsqlParameter("@Note", NpgsqlDbType.Varchar, MaxCheckInNoteLength) { Value = (object?)note ?? DBNull.Value },
                NowParam()
            };
            return _database.ExecuteScalar<int>(TrackingQueries.InsertCheckIn, parameters);
        }

        private TrackingCheckIn? GetCheckIn(int checkInId)
        {
            var parameters = new List<NpgsqlParameter>
            {
                new NpgsqlParameter("@CheckInId", NpgsqlDbType.Integer) { Value = checkInId }
            };
            var rows = _database.ExecuteQuery(TrackingQueries.GetCheckIn, parameters);
            return rows.Count == 0 ? null : ConvertDBRowToCheckIn(rows[0]);
        }

        /* ===================== SUMMARIES ===================== */

        public TrackingDayDto GetDay(DateOnly? date)
        {
            DateOnly day = date ?? AppClock.Today;
            var (from, to) = DayBounds(day, day);

            var checkIns = QueryCheckIns(null, day, day);
            var sessions = QuerySessions(null, from, to, "Completed", AllSessions).Select(ToSpan).ToList();

            return new TrackingDayDto
            {
                Day = day,
                OpenTimer = GetOpenTimer(),
                Nodes = BuildDay(checkIns, sessions),
                CheckIns = checkIns.Count,
                FocusSessions = sessions.Count,
                FocusMinutes = ToMinutes(sessions.Sum(s => (long)s.FocusedSeconds))
            };
        }

        // Defaults to the last 30 days ending today. Null when the node doesn't exist.
        public TrackingNodeSummaryDto? GetNodeSummary(int nodeId, DateOnly? from, DateOnly? to)
        {
            DateOnly end = to ?? AppClock.Today;
            DateOnly start = from ?? end.AddDays(-(DefaultSummaryDays - 1));
            if (end < start)
                throw new ArgumentException("'to' must not be before 'from'.");

            var (fromTime, toTime) = DayBounds(start, end);
            return GetNodeSummary(nodeId, start, end, fromTime, toTime, null);
        }

        /*
         * One node over an exact window: check-ins on days [from, to], sessions
         * started within [fromTime, toTime]. Includes the session list. Null when
         * the node doesn't exist.
         */
        public TrackingNodeSummaryDto? GetNodeSummary(int nodeId, DateOnly from, DateOnly to, DateTime fromTime, DateTime toTime, string? role)
        {
            FieldValidator.ValidateId(nodeId, "Knowledge Node ID");

            var node = GetNode(nodeId);
            if (node == null) return null;

            var info = ToNodeInfo(node);
            var checkIns = QueryCheckIns(nodeId, from, to);
            var sessions = QuerySessions(nodeId, fromTime, toTime, null, AllSessions)
                .Where(s => !IsOpen(s.Status))
                .ToList();

            var summary = BuildNode(
                info, from, to,
                checkIns.Select(c => c.Day),
                sessions.Where(s => s.Status == "Completed").Select(ToSpan),
                role);
            summary.Sessions = sessions;
            return summary;
        }

        // All-time tracking for a node's meta data. Doesn't check the node exists.
        public KnowledgeNodeTicksDto GetNodeTicks(int nodeId)
        {
            var days = _database.ExecuteQuery(TrackingQueries.GetNodeCheckInDays, new() { NodeIdParam(nodeId) })
                .Select(row => row["Day"] is DateOnly d ? d : DateOnly.FromDateTime(Convert.ToDateTime(row["Day"])));
            var totals = _database.ExecuteQuery(TrackingQueries.GetNodeFocusTotals, new() { NodeIdParam(nodeId) })[0];

            return BuildTicks(
                days,
                Convert.ToInt32(totals["FocusSessions"]),
                Convert.ToInt64(totals["FocusSeconds"]),
                Convert.ToInt32(totals["OpenSessions"]) > 0,
                AppClock.Today);
        }

        // A season's tracking, for SeasonService. The window is the season's.
        public SeasonTrackingDto GetSeasonTracking(DateTime fromTime, DateTime toTime, IReadOnlyCollection<SeasonDomain> members)
        {
            DateOnly from = DateOnly.FromDateTime(fromTime);
            DateOnly to = DateOnly.FromDateTime(toTime);

            var checkIns = QueryCheckIns(null, from, to)
                .Select(c => new CheckInDay(new NodeInfo(c.NodeId, c.NodeTitle, c.DomainId, c.DomainName), c.Day))
                .ToList();
            var sessions = QuerySessions(null, fromTime, toTime, "Completed", AllSessions).Select(ToSpan).ToList();

            return BuildSeason(from, to, checkIns, sessions, members);
        }

        /* ===================== HELPERS ===================== */

        // [first day 00:00, last day 23:59:59.999999]; Postgres keeps microseconds.
        public static (DateTime From, DateTime To) DayBounds(DateOnly first, DateOnly last) =>
            (first.ToDateTime(TimeOnly.MinValue), last.AddDays(1).ToDateTime(TimeOnly.MinValue).AddTicks(-10));

        private Dictionary<string, object>? GetNode(int nodeId)
        {
            var rows = _database.ExecuteQuery(TrackingQueries.GetNode, new() { NodeIdParam(nodeId) });
            return rows.Count == 0 ? null : rows[0];
        }

        // Null when missing; throws when archived, since new tracking shouldn't land there.
        private Dictionary<string, object>? RequireTrackableNode(int nodeId)
        {
            var node = GetNode(nodeId);
            if (node != null && Convert.ToBoolean(node["IsArchived"]))
                throw new ArgumentException($"Knowledge Node '{node["NodeTitle"]}' is archived. Unarchive it before tracking it.");
            return node;
        }

        private List<TrackingSession> QuerySessions(int? nodeId, DateTime? from, DateTime? to, string? status, int limit)
        {
            var now = AppClock.Now;
            var parameters = new List<NpgsqlParameter>
            {
                new NpgsqlParameter("@NodeId", NpgsqlDbType.Integer) { Value = (object?)nodeId ?? DBNull.Value },
                new NpgsqlParameter("@Status", NpgsqlDbType.Varchar, 20) { Value = (object?)status ?? DBNull.Value },
                new NpgsqlParameter("@From", NpgsqlDbType.Timestamp) { Value = (object?)from ?? DBNull.Value },
                new NpgsqlParameter("@To", NpgsqlDbType.Timestamp) { Value = (object?)to ?? DBNull.Value },
                new NpgsqlParameter("@Limit", NpgsqlDbType.Integer) { Value = limit }
            };

            return _database.ExecuteQuery(TrackingQueries.GetSessions, parameters)
                .Select(row => ApplyLive(ConvertDBRowToSession(row), now))
                .ToList();
        }

        private List<TrackingCheckIn> QueryCheckIns(int? nodeId, DateOnly? from, DateOnly? to)
        {
            var parameters = new List<NpgsqlParameter>
            {
                new NpgsqlParameter("@NodeId", NpgsqlDbType.Integer) { Value = (object?)nodeId ?? DBNull.Value },
                new NpgsqlParameter("@From", NpgsqlDbType.Date) { Value = (object?)from ?? DBNull.Value },
                new NpgsqlParameter("@To", NpgsqlDbType.Date) { Value = (object?)to ?? DBNull.Value }
            };

            return _database.ExecuteQuery(TrackingQueries.GetCheckIns, parameters)
                .Select(ConvertDBRowToCheckIn)
                .ToList();
        }

        private static FocusSpan ToSpan(TrackingSession s) =>
            new(new NodeInfo(s.NodeId, s.NodeTitle, s.DomainId, s.DomainName), s.StartedAt, s.FocusedSeconds);

        private static NodeInfo ToNodeInfo(Dictionary<string, object> row) => new(
            Convert.ToInt32(row["NodeId"]),
            row["NodeTitle"].ToString() ?? string.Empty,
            Convert.ToInt32(row["DomainId"]),
            row["DomainName"].ToString() ?? string.Empty);

        private static NpgsqlParameter NodeIdParam(int nodeId) =>
            new("@NodeId", NpgsqlDbType.Integer) { Value = nodeId };

        private static NpgsqlParameter SessionIdParam(int sessionId) =>
            new("@SessionId", NpgsqlDbType.Integer) { Value = sessionId };

        private static NpgsqlParameter NowParam() =>
            new("@Now", NpgsqlDbType.Timestamp) { Value = AppClock.Now };

        private static object NullIfBlank(string? value) =>
            string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();

        private static string? NullIfBlankString(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        /* ===================== DATA TYPE CONVERTERS (MAPPERS) ===================== */

        private static TrackingSession ConvertDBRowToSession(Dictionary<string, object> row) => new()
        {
            SessionId = Convert.ToInt32(row["SessionId"]),
            NodeId = Convert.ToInt32(row["NodeId"]),
            NodeTitle = row["NodeTitle"].ToString(),
            DomainId = Convert.ToInt32(row["DomainId"]),
            DomainName = row["DomainName"].ToString(),
            Status = row["Status"].ToString(),
            PlannedMinutes = Convert.ToInt32(row["PlannedMinutes"]),
            StartedAt = Convert.ToDateTime(row["StartedAt"]),
            PausedAt = row["PausedAt"] == DBNull.Value ? null : Convert.ToDateTime(row["PausedAt"]),
            PausedSeconds = Convert.ToInt32(row["PausedSeconds"]),
            EndedAt = row["EndedAt"] == DBNull.Value ? null : Convert.ToDateTime(row["EndedAt"]),
            FocusedSeconds = row["FocusedSeconds"] == DBNull.Value ? 0 : Convert.ToInt32(row["FocusedSeconds"]),
            Note = row["Note"] == DBNull.Value ? null : row["Note"].ToString()
        };

        private static TrackingCheckIn ConvertDBRowToCheckIn(Dictionary<string, object> row) => new()
        {
            CheckInId = Convert.ToInt32(row["CheckInId"]),
            NodeId = Convert.ToInt32(row["NodeId"]),
            NodeTitle = row["NodeTitle"].ToString(),
            DomainId = Convert.ToInt32(row["DomainId"]),
            DomainName = row["DomainName"].ToString(),
            Day = row["Day"] is DateOnly d ? d : DateOnly.FromDateTime(Convert.ToDateTime(row["Day"])),
            Note = row["Note"] == DBNull.Value ? null : row["Note"].ToString(),
            CreatedAt = Convert.ToDateTime(row["CreatedAt"]),
            SessionId = row["SessionId"] == DBNull.Value ? null : Convert.ToInt32(row["SessionId"])
        };
    }
}
