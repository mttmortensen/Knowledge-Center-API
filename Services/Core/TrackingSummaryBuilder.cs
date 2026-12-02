using Knowledge_Center_API.Models.Seasons;
using Knowledge_Center_API.Models.Tracking;

namespace Knowledge_Center_API.Services.Core
{
    /*
     * The arithmetic behind Tracking: live timer values, streaks, and the
     * per-node and per-season summaries. Pure, so the database path and demo
     * mode share it, and it's testable without a database.
     */
    public static class TrackingSummaryBuilder
    {
        public sealed record NodeInfo(int NodeId, string NodeTitle, int DomainId, string DomainName);

        public sealed record CheckInDay(NodeInfo Node, DateOnly Day);

        // A completed focus session.
        public sealed record FocusSpan(NodeInfo Node, DateTime StartedAt, int FocusedSeconds);

        /* ===================== TIMER ===================== */

        // Wall time since the start, minus pauses (including one in progress).
        public static int FocusedSeconds(DateTime startedAt, int pausedSeconds, DateTime? pausedAt, DateTime now)
        {
            double elapsed = (now - startedAt).TotalSeconds;
            double pausing = pausedAt.HasValue ? Math.Max(0, (now - pausedAt.Value).TotalSeconds) : 0;
            return (int)Math.Max(0, Math.Floor(elapsed - pausedSeconds - pausing));
        }

        // Paused time with a pause in progress folded in.
        public static int TotalPausedSeconds(int pausedSeconds, DateTime? pausedAt, DateTime now) =>
            pausedSeconds + (pausedAt.HasValue ? (int)Math.Max(0, Math.Floor((now - pausedAt.Value).TotalSeconds)) : 0);

        public static bool IsOpen(string status) => status is "Running" or "Paused";

        // Fills in the computed fields. Open sessions are measured against now.
        public static TrackingSession ApplyLive(TrackingSession session, DateTime now)
        {
            if (IsOpen(session.Status))
            {
                session.FocusedSeconds = FocusedSeconds(session.StartedAt, session.PausedSeconds, session.PausedAt, now);
                session.RemainingSeconds = Math.Max(0, session.PlannedMinutes * 60 - session.FocusedSeconds);
            }
            else
            {
                session.RemainingSeconds = null;
            }

            session.IsPlannedTimeUp = session.FocusedSeconds >= session.PlannedMinutes * 60;
            return session;
        }

        public static int ToMinutes(long seconds) => (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero);

        /* ===================== STREAKS ===================== */

        // Current: consecutive days ending at `to`, or at the day before when
        // `to` isn't ticked yet. Longest: the longest run among `days`.
        public static (int Current, int Longest) Streaks(IEnumerable<DateOnly> days, DateOnly to)
        {
            var set = days.Where(d => d <= to).ToHashSet();

            int current = 0;
            DateOnly cursor = set.Contains(to) ? to : to.AddDays(-1);
            while (set.Contains(cursor))
            {
                current++;
                cursor = cursor.AddDays(-1);
            }

            int longest = 0, run = 0;
            DateOnly? previous = null;
            foreach (var day in set.OrderBy(d => d))
            {
                run = previous.HasValue && day.DayNumber == previous.Value.DayNumber + 1 ? run + 1 : 1;
                longest = Math.Max(longest, run);
                previous = day;
            }

            return (current, longest);
        }

        /* ===================== SUMMARIES ===================== */

        public static TrackingNodeSummaryDto BuildNode(
            NodeInfo node, DateOnly from, DateOnly to,
            IEnumerable<DateOnly> checkInDays, IEnumerable<FocusSpan> completedSessions,
            string? role = null)
        {
            var ticks = checkInDays.Where(d => d >= from && d <= to).ToList();
            var days = ticks.Distinct().OrderBy(d => d).ToList();
            var sessions = completedSessions.ToList();
            var (current, longest) = Streaks(days, to);
            int daysInRange = Math.Max(1, to.DayNumber - from.DayNumber + 1);

            return new TrackingNodeSummaryDto
            {
                NodeId = node.NodeId,
                NodeTitle = node.NodeTitle,
                DomainId = node.DomainId,
                DomainName = node.DomainName,
                Role = role,
                From = from,
                To = to,
                DaysInRange = daysInRange,
                Ticks = ticks.Count,
                CheckInDays = days.Count,
                Consistency = Math.Round(100.0 * days.Count / daysInRange, 1),
                CheckInDates = days,
                LastCheckIn = days.Count == 0 ? null : days[^1],
                CurrentStreak = current,
                LongestStreak = longest,
                FocusSessions = sessions.Count,
                FocusMinutes = ToMinutes(sessions.Sum(s => (long)s.FocusedSeconds)),
                LastFocusAt = sessions.Count == 0 ? null : sessions.Max(s => s.StartedAt)
            };
        }

        public static SeasonTrackingDto BuildSeason(
            DateOnly from, DateOnly to,
            IReadOnlyCollection<CheckInDay> checkIns,
            IReadOnlyCollection<FocusSpan> sessions,
            IReadOnlyCollection<SeasonDomain> members)
        {
            var roles = members.ToDictionary(m => m.DomainId, m => m.Role);
            string RoleOf(int domainId) => roles.GetValueOrDefault(domainId, SeasonStatsBuilder.Outside);

            var nodes = checkIns.Select(c => c.Node)
                .Concat(sessions.Select(s => s.Node))
                .GroupBy(n => n.NodeId)
                .Select(g => g.First())
                .Select(n => BuildNode(
                    n, from, to,
                    checkIns.Where(c => c.Node.NodeId == n.NodeId).Select(c => c.Day),
                    sessions.Where(s => s.Node.NodeId == n.NodeId),
                    RoleOf(n.DomainId)))
                .OrderBy(n => RoleRank(n.Role!))
                .ThenByDescending(n => n.Ticks)
                .ThenByDescending(n => n.FocusMinutes)
                .ThenBy(n => n.NodeTitle, StringComparer.OrdinalIgnoreCase)
                .ToList();

            long totalSeconds = sessions.Sum(s => (long)s.FocusedSeconds);
            long focusSeconds = sessions.Where(s => RoleOf(s.Node.DomainId) == "Focus").Sum(s => (long)s.FocusedSeconds);

            int trackedDays = checkIns.Select(c => c.Day)
                .Concat(sessions.Select(s => DateOnly.FromDateTime(s.StartedAt)))
                .Distinct()
                .Count();

            return new SeasonTrackingDto
            {
                CheckIns = checkIns.Count,
                FocusSessions = sessions.Count,
                FocusMinutes = ToMinutes(totalSeconds),
                TrackedDays = trackedDays,
                FocusMinutesShare = totalSeconds == 0 ? 0 : Math.Round(100.0 * focusSeconds / totalSeconds, 1),
                Nodes = nodes
            };
        }

        // A node's all-time meta data.
        public static KnowledgeNodeTicksDto BuildTicks(
            IEnumerable<DateOnly> checkInDays, int focusSessions, long focusSeconds, bool timerOpen, DateOnly today)
        {
            var ticks = checkInDays.ToList();
            var days = ticks.Distinct().ToList();
            var (current, longest) = Streaks(days, today);
            int ticksToday = ticks.Count(d => d == today);

            return new KnowledgeNodeTicksDto
            {
                Ticks = ticks.Count,
                TickDays = days.Count,
                TicksToday = ticksToday,
                TickedToday = ticksToday > 0,
                LastTick = days.Count == 0 ? null : days.Max(),
                CurrentStreak = current,
                LongestStreak = longest,
                FocusSessions = focusSessions,
                FocusMinutes = ToMinutes(focusSeconds),
                TimerOpen = timerOpen
            };
        }

        // One day: every node ticked off or focused on.
        public static List<TrackingDayNodeDto> BuildDay(IEnumerable<TrackingCheckIn> checkIns, IEnumerable<FocusSpan> sessions)
        {
            var byNode = new Dictionary<int, TrackingDayNodeDto>();

            TrackingDayNodeDto Entry(int nodeId, string title, int domainId, string domainName)
            {
                if (!byNode.TryGetValue(nodeId, out var entry))
                {
                    entry = new TrackingDayNodeDto { NodeId = nodeId, NodeTitle = title, DomainId = domainId, DomainName = domainName };
                    byNode[nodeId] = entry;
                }
                return entry;
            }

            foreach (var c in checkIns)
            {
                var entry = Entry(c.NodeId, c.NodeTitle, c.DomainId, c.DomainName);
                entry.CheckedIn = true;
                entry.Ticks += 1;
                entry.CheckInNote ??= c.Note;
            }

            foreach (var group in sessions.GroupBy(s => s.Node.NodeId))
            {
                var n = group.First().Node;
                var entry = Entry(n.NodeId, n.NodeTitle, n.DomainId, n.DomainName);
                entry.FocusSessions = group.Count();
                entry.FocusMinutes = ToMinutes(group.Sum(s => (long)s.FocusedSeconds));
            }

            return byNode.Values
                .OrderByDescending(n => n.CheckedIn)
                .ThenByDescending(n => n.FocusMinutes)
                .ThenBy(n => n.NodeTitle, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static int RoleRank(string role) => role switch
        {
            "Focus" => 0,
            "Passive" => 1,
            _ => 2
        };
    }
}
