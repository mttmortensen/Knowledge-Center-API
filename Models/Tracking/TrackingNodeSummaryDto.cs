namespace Knowledge_Center_API.Models.Tracking
{
    /*
     * Tracking for one Knowledge Node over a date range: GET
     * /api/tracking/knowledge-node/{nodeId}, GET /api/seasons/{id}/tracking/{nodeId},
     * and (without Sessions) each entry of a season's Stats.Tracking.Nodes.
     */
    public class TrackingNodeSummaryDto
    {
        public int NodeId { get; set; }
        public string NodeTitle { get; set; }
        public int DomainId { get; set; }
        public string DomainName { get; set; }
        // In a season: "Focus", "Passive" or "Outside". Null outside a season.
        public string? Role { get; set; }

        public DateOnly From { get; set; }
        public DateOnly To { get; set; }
        public int DaysInRange { get; set; }

        // Every Tick in the range; a node can be ticked many times a day.
        public int Ticks { get; set; }
        // Distinct days with a Tick.
        public int CheckInDays { get; set; }
        // Share (0-100) of DaysInRange the node was ticked off.
        public double Consistency { get; set; }
        public List<DateOnly> CheckInDates { get; set; } = new();
        public DateOnly? LastCheckIn { get; set; }
        // Consecutive ticked-off days ending at To, or the day before when To
        // isn't ticked yet (so today doesn't break a streak before it's over).
        public int CurrentStreak { get; set; }
        public int LongestStreak { get; set; }

        // Completed focus sessions only.
        public int FocusSessions { get; set; }
        public int FocusMinutes { get; set; }
        public DateTime? LastFocusAt { get; set; }

        // Completed and cancelled sessions in the range, newest first. Null in
        // season stats lists.
        public List<TrackingSession>? Sessions { get; set; }
    }
}
