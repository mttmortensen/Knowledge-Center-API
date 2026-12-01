namespace Knowledge_Center_API.Models.Tracking
{
    /*
     * PUT /api/tracking/check-ins/{nodeId}
     */
    public class TrackingCheckInDto
    {
        // Defaults to today. Can be back-dated, not future-dated.
        public DateOnly? Day { get; set; }
        public string? Note { get; set; }
    }
}
