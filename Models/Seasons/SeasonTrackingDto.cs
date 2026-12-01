using Knowledge_Center_API.Models.Tracking;

namespace Knowledge_Center_API.Models.Seasons
{
    /*
     * Focus timers and daily tick-offs during the season's window.
     */
    public class SeasonTrackingDto
    {
        public int CheckIns { get; set; }
        public int FocusSessions { get; set; }
        public int FocusMinutes { get; set; }
        // Days with any tick-off or completed focus session.
        public int TrackedDays { get; set; }
        // Share (0-100) of focus minutes spent on nodes in Focus domains.
        public double FocusMinutesShare { get; set; }
        // Every node with tracking in the window: Focus role first, then by
        // tick-off days and focus minutes.
        public List<TrackingNodeSummaryDto> Nodes { get; set; } = new();
    }
}
