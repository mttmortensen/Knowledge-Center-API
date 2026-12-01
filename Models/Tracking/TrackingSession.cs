namespace Knowledge_Center_API.Models.Tracking
{
    /*
     * A focus timer (pomodoro style) run against a Knowledge Node.
     *
     * Status is Running, Paused, Completed or Cancelled. While the session is
     * open, FocusedSeconds and RemainingSeconds are computed live from the
     * server's clock; once it's closed FocusedSeconds is fixed and
     * RemainingSeconds is null.
     */
    public class TrackingSession
    {
        public int SessionId { get; set; }
        public int NodeId { get; set; }
        public string NodeTitle { get; set; }
        public int DomainId { get; set; }
        public string DomainName { get; set; }
        public string Status { get; set; }
        public int PlannedMinutes { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime? PausedAt { get; set; }
        // Total paused time so far, not counting a pause still in progress.
        public int PausedSeconds { get; set; }
        public DateTime? EndedAt { get; set; }
        public int FocusedSeconds { get; set; }
        public string? Note { get; set; }

        // Open sessions only: seconds left of PlannedMinutes, 0 once it's up.
        public int? RemainingSeconds { get; set; }
        // Focused time has reached PlannedMinutes. The timer doesn't stop by
        // itself; the client stops it.
        public bool IsPlannedTimeUp { get; set; }
    }
}
