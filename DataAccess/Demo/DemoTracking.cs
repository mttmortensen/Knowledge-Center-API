using Knowledge_Center_API.Models.Seasons;
using Knowledge_Center_API.Models.Tracking;
using Knowledge_Center_API.Services.Core;
using static Knowledge_Center_API.Services.Core.TrackingSummaryBuilder;

namespace Knowledge_Center_API.DataAccess.Demo
{
    /*
     * The same Tracking reads TrackingService serves, over DemoData's in-memory
     * sessions and tick-offs.
     */
    public static class DemoTracking
    {
        // The demo timer always reads as started ten minutes ago, however long
        // the process has been up.
        public static TrackingSession? OpenTimer()
        {
            var open = DemoData.TrackingSessions.FirstOrDefault(s => IsOpen(s.Status));
            if (open == null) return null;

            var now = AppClock.Now;
            return ApplyLive(Copy(open, startedAt: now.AddMinutes(-10)), now);
        }

        public static List<TrackingSession> Sessions(int? nodeId, DateTime? from, DateTime? to, string? status, int limit) =>
            DemoData.TrackingSessions
                .Where(s => !IsOpen(s.Status))
                .Where(s => nodeId == null || s.NodeId == nodeId)
                .Where(s => status == null || s.Status == status)
                .Where(s => (from == null || s.StartedAt >= from) && (to == null || s.StartedAt <= to))
                .OrderByDescending(s => s.StartedAt)
                .Take(limit)
                .Select(s => ApplyLive(Copy(s), AppClock.Now))
                .Concat(OpenTimerIfMatches(nodeId, from, to, status))
                .OrderByDescending(s => s.StartedAt)
                .Take(limit)
                .ToList();

        public static List<TrackingCheckIn> CheckIns(int? nodeId, DateOnly? from, DateOnly? to) =>
            DemoData.TrackingCheckIns
                .Where(c => nodeId == null || c.NodeId == nodeId)
                .Where(c => (from == null || c.Day >= from) && (to == null || c.Day <= to))
                .OrderByDescending(c => c.Day)
                .ThenBy(c => c.NodeTitle)
                .ToList();

        public static TrackingDayDto Day(DateOnly day)
        {
            var (from, to) = TrackingService.DayBounds(day, day);
            var checkIns = CheckIns(null, day, day);
            var spans = Completed(null, from, to);

            return new TrackingDayDto
            {
                Day = day,
                OpenTimer = OpenTimer(),
                Nodes = BuildDay(checkIns, spans),
                CheckIns = checkIns.Count,
                FocusSessions = spans.Count,
                FocusMinutes = ToMinutes(spans.Sum(s => (long)s.FocusedSeconds))
            };
        }

        public static TrackingNodeSummaryDto? NodeSummary(int nodeId, DateOnly from, DateOnly to, DateTime fromTime, DateTime toTime, string? role)
        {
            var node = DemoData.KnowledgeNodes.FirstOrDefault(n => n.Id == nodeId);
            if (node == null) return null;

            var info = new NodeInfo(node.Id, node.Title, node.DomainId, DemoData.Domains.First(d => d.DomainId == node.DomainId).DomainName);
            var summary = BuildNode(
                info, from, to,
                CheckIns(nodeId, from, to).Select(c => c.Day),
                Completed(nodeId, fromTime, toTime),
                role);
            summary.Sessions = Sessions(nodeId, fromTime, toTime, null, int.MaxValue)
                .Where(s => !IsOpen(s.Status))
                .ToList();
            return summary;
        }

        public static KnowledgeNodeTicksDto NodeTicks(int nodeId)
        {
            var completed = DemoData.TrackingSessions.Where(s => s.NodeId == nodeId && s.Status == "Completed").ToList();
            return BuildTicks(
                DemoData.TrackingCheckIns.Where(c => c.NodeId == nodeId).Select(c => c.Day),
                completed.Count,
                completed.Sum(s => (long)s.FocusedSeconds),
                DemoData.TrackingSessions.Any(s => s.NodeId == nodeId && IsOpen(s.Status)),
                AppClock.Today);
        }

        public static SeasonTrackingDto SeasonTracking(DateTime fromTime, DateTime toTime, IReadOnlyCollection<SeasonDomain> members)
        {
            DateOnly from = DateOnly.FromDateTime(fromTime);
            DateOnly to = DateOnly.FromDateTime(toTime);

            var checkIns = CheckIns(null, from, to)
                .Select(c => new CheckInDay(new NodeInfo(c.NodeId, c.NodeTitle, c.DomainId, c.DomainName), c.Day))
                .ToList();

            return BuildSeason(from, to, checkIns, Completed(null, fromTime, toTime), members);
        }

        // Days with a tick-off or a completed focus session, for season ActiveDays.
        public static IEnumerable<DateTime> TrackedDays(DateTime fromTime, DateTime toTime) =>
            CheckIns(null, DateOnly.FromDateTime(fromTime), DateOnly.FromDateTime(toTime))
                .Select(c => c.Day.ToDateTime(TimeOnly.MinValue))
                .Concat(Completed(null, fromTime, toTime).Select(s => s.StartedAt.Date));

        private static List<FocusSpan> Completed(int? nodeId, DateTime from, DateTime to) =>
            Sessions(nodeId, from, to, "Completed", int.MaxValue)
                .Select(s => new FocusSpan(new NodeInfo(s.NodeId, s.NodeTitle, s.DomainId, s.DomainName), s.StartedAt, s.FocusedSeconds))
                .ToList();

        private static IEnumerable<TrackingSession> OpenTimerIfMatches(int? nodeId, DateTime? from, DateTime? to, string? status)
        {
            var open = OpenTimer();
            if (open != null && (nodeId == null || open.NodeId == nodeId) && (status == null || open.Status == status)
                && (from == null || open.StartedAt >= from) && (to == null || open.StartedAt <= to))
                yield return open;
        }

        private static TrackingSession Copy(TrackingSession s, DateTime? startedAt = null) => new()
        {
            SessionId = s.SessionId,
            NodeId = s.NodeId,
            NodeTitle = s.NodeTitle,
            DomainId = s.DomainId,
            DomainName = s.DomainName,
            Status = s.Status,
            PlannedMinutes = s.PlannedMinutes,
            StartedAt = startedAt ?? s.StartedAt,
            PausedAt = s.PausedAt,
            PausedSeconds = s.PausedSeconds,
            EndedAt = s.EndedAt,
            FocusedSeconds = s.FocusedSeconds,
            Note = s.Note
        };
    }
}
