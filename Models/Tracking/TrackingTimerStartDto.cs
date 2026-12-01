namespace Knowledge_Center_API.Models.Tracking
{
    /*
     * POST /api/tracking/timer/start
     */
    public class TrackingTimerStartDto
    {
        public int NodeId { get; set; }
        // 1-240. Defaults to 25.
        public int? PlannedMinutes { get; set; }
        public string? Note { get; set; }
    }
}
