namespace Knowledge_Center_API.Models.Tracking
{
    /*
     * GET /api/tracking/day
     *
     * One day of tracking: what was ticked off, what was focused on, and the
     * timer if one is open.
     */
    public class TrackingDayDto
    {
        public DateOnly Day { get; set; }
        public TrackingSession? OpenTimer { get; set; }
        // Every node that was ticked off or had a completed focus session that day.
        public List<TrackingDayNodeDto> Nodes { get; set; } = new();
        public int CheckIns { get; set; }
        public int FocusSessions { get; set; }
        public int FocusMinutes { get; set; }
    }

    public class TrackingDayNodeDto
    {
        public int NodeId { get; set; }
        public string NodeTitle { get; set; }
        public int DomainId { get; set; }
        public string DomainName { get; set; }
        public bool CheckedIn { get; set; }
        // Ticks that day; a node can be ticked many times a day.
        public int Ticks { get; set; }
        public string? CheckInNote { get; set; }
        public int FocusSessions { get; set; }
        public int FocusMinutes { get; set; }
    }
}
