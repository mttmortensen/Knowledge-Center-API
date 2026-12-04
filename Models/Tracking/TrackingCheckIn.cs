namespace Knowledge_Center_API.Models.Tracking
{
    /*
     * A Knowledge Node ticked off for a day.
     */
    public class TrackingCheckIn
    {
        public int CheckInId { get; set; }
        public int NodeId { get; set; }
        public string NodeTitle { get; set; }
        public int DomainId { get; set; }
        public string DomainName { get; set; }
        public DateOnly Day { get; set; }
        public string? Note { get; set; }
        public DateTime CreatedAt { get; set; }
        /* The timer whose saving made this Tick; null for one made by hand. */
        public int? SessionId { get; set; }
    }
}
