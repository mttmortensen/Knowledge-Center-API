namespace Knowledge_Center_API.Models.Tracking
{
    /*
     * POST /api/tracking/timer/stop
     */
    public class TrackingTimerStopDto
    {
        // Replaces the session's note when given; empty clears it.
        public string? Note { get; set; }
        // Also tick the node off for today.
        public bool CheckIn { get; set; }
    }
}
