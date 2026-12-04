namespace Knowledge_Center_API.DataAccess
{
    public class TrackingQueries
    {
        /* ===================== NODES ===================== */

        public static readonly string GetNode = @"
            SELECT kn.""Id"" AS ""NodeId"", kn.""Title"" AS ""NodeTitle"", kn.""IsArchived"",
                   d.""DomainId"", d.""DomainName""
            FROM ""KnowledgeNodes"" kn
            JOIN ""Domains"" d ON d.""DomainId"" = kn.""DomainId""
            WHERE kn.""Id"" = @NodeId;
        ";

        /* ===================== SESSIONS ===================== */

        private const string SessionColumns = @"
            s.""SessionId"", s.""NodeId"", kn.""Title"" AS ""NodeTitle"", d.""DomainId"", d.""DomainName"",
            s.""Status"", s.""PlannedMinutes"", s.""StartedAt"", s.""PausedAt"", s.""PausedSeconds"",
            s.""EndedAt"", s.""FocusedSeconds"", s.""Note""
        ";

        private const string SessionFrom = @"
            FROM ""TrackingSessions"" s
            JOIN ""KnowledgeNodes"" kn ON kn.""Id"" = s.""NodeId""
            JOIN ""Domains"" d ON d.""DomainId"" = kn.""DomainId""
        ";

        // The unique index on open sessions rejects a second one (23505).
        public static readonly string InsertSession = @"
            INSERT INTO ""TrackingSessions"" (""NodeId"", ""Status"", ""PlannedMinutes"", ""StartedAt"", ""Note"")
            VALUES (@NodeId, 'Running', @PlannedMinutes, @Now, @Note)
            RETURNING ""SessionId"";
        ";

        public static readonly string GetOpenSession = $@"
            SELECT {SessionColumns}
            {SessionFrom}
            WHERE s.""Status"" IN ('Running', 'Paused');
        ";

        public static readonly string GetSessionById = $@"
            SELECT {SessionColumns}
            {SessionFrom}
            WHERE s.""SessionId"" = @SessionId;
        ";

        // Every filter is optional. Newest first.
        public static readonly string GetSessions = $@"
            SELECT {SessionColumns}
            {SessionFrom}
            WHERE (@NodeId IS NULL OR s.""NodeId"" = @NodeId)
              AND (@Status IS NULL OR s.""Status"" = @Status)
              AND (@From IS NULL OR s.""StartedAt"" >= @From)
              AND (@To IS NULL OR s.""StartedAt"" <= @To)
            ORDER BY s.""StartedAt"" DESC, s.""SessionId"" DESC
            LIMIT @Limit;
        ";

        // The state transitions below only touch the row while it's still in the
        // state the service read, so two clients racing can't both win.
        public static readonly string PauseSession = @"
            UPDATE ""TrackingSessions""
            SET ""Status"" = 'Paused', ""PausedAt"" = @Now
            WHERE ""SessionId"" = @SessionId AND ""Status"" = 'Running';
        ";

        public static readonly string ResumeSession = @"
            UPDATE ""TrackingSessions""
            SET ""Status"" = 'Running', ""PausedAt"" = NULL, ""PausedSeconds"" = @PausedSeconds
            WHERE ""SessionId"" = @SessionId AND ""Status"" = 'Paused';
        ";

        public static readonly string CloseSession = @"
            UPDATE ""TrackingSessions""
            SET ""Status"" = @NewStatus, ""EndedAt"" = @Now, ""PausedAt"" = NULL,
                ""PausedSeconds"" = @PausedSeconds, ""FocusedSeconds"" = @FocusedSeconds, ""Note"" = @Note
            WHERE ""SessionId"" = @SessionId AND ""Status"" = @ExpectedStatus;
        ";

        // Open sessions are cancelled, not deleted.
        public static readonly string DeleteClosedSession = @"
            DELETE FROM ""TrackingSessions""
            WHERE ""SessionId"" = @SessionId AND ""Status"" IN ('Completed', 'Cancelled');
        ";

        // All-time totals for one node's meta data.
        public static readonly string GetNodeFocusTotals = @"
            SELECT COUNT(*) FILTER (WHERE ""Status"" = 'Completed') AS ""FocusSessions"",
                   COALESCE(SUM(""FocusedSeconds"") FILTER (WHERE ""Status"" = 'Completed'), 0) AS ""FocusSeconds"",
                   COUNT(*) FILTER (WHERE ""Status"" IN ('Running', 'Paused')) AS ""OpenSessions""
            FROM ""TrackingSessions""
            WHERE ""NodeId"" = @NodeId;
        ";

        public static readonly string GetNodeCheckInDays = @"
            SELECT ""Day"" FROM ""TrackingCheckIns""
            WHERE ""NodeId"" = @NodeId;
        ";

        /* ===================== CHECK-INS ===================== */

        private const string CheckInColumns = @"
            c.""CheckInId"", c.""NodeId"", kn.""Title"" AS ""NodeTitle"", d.""DomainId"", d.""DomainName"",
            c.""Day"", c.""Note"", c.""CreatedAt"", c.""SessionId""
        ";

        private const string CheckInFrom = @"
            FROM ""TrackingCheckIns"" c
            JOIN ""KnowledgeNodes"" kn ON kn.""Id"" = c.""NodeId""
            JOIN ""Domains"" d ON d.""DomainId"" = kn.""DomainId""
        ";

        // Every Tick is its own row: a node can be ticked off many times a day.
        public static readonly string InsertCheckIn = @"
            INSERT INTO ""TrackingCheckIns"" (""NodeId"", ""Day"", ""Note"", ""CreatedAt"", ""SessionId"")
            VALUES (@NodeId, @Day, @Note, @Now, @SessionId)
            RETURNING ""CheckInId"";
        ";

        public static readonly string GetCheckIn = $@"
            SELECT {CheckInColumns}
            {CheckInFrom}
            WHERE c.""CheckInId"" = @CheckInId;
        ";

        // Takes back the day's latest Tick on the node.
        public static readonly string DeleteLatestCheckIn = @"
            DELETE FROM ""TrackingCheckIns""
            WHERE ""CheckInId"" = (
                SELECT ""CheckInId"" FROM ""TrackingCheckIns""
                WHERE ""NodeId"" = @NodeId AND ""Day"" = @Day
                ORDER BY ""CreatedAt"" DESC, ""CheckInId"" DESC
                LIMIT 1
            );
        ";

        // Every filter is optional. Newest day first.
        public static readonly string GetCheckIns = $@"
            SELECT {CheckInColumns}
            {CheckInFrom}
            WHERE (@NodeId IS NULL OR c.""NodeId"" = @NodeId)
              AND (@From IS NULL OR c.""Day"" >= @From)
              AND (@To IS NULL OR c.""Day"" <= @To)
            ORDER BY c.""Day"" DESC, c.""CreatedAt"" DESC, c.""CheckInId"" DESC;
        ";
    }
}
