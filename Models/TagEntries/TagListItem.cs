namespace Knowledge_Center_API.Models.TagEntries
{
    /// <summary>
    /// A tag as the tag list returns it: with how many log entries carry it.
    /// Kept apart from <see cref="Tags"/> so tags embedded in log entries don't grow a count.
    /// </summary>
    public class TagListItem
    {
        public int TagId { get; set; }
        public string Name { get; set; }
        public int UsageCount { get; set; }
    }
}
