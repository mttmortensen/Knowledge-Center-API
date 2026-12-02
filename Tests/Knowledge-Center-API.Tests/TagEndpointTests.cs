using System.Net;
using System.Net.Http.Json;

namespace Knowledge_Center_API.Tests
{
    /*
     * The tag list carries each tag's usage count: how many log entries carry it.
     */
    public class TagDbFixture : IDisposable
    {
        public TestApiFactory Factory { get; } = new();

        public TagDbFixture()
        {
            if (string.IsNullOrWhiteSpace(TestDatabase.ConnectionString)) return;
            TestDatabase.Reset();
        }

        public HttpClient CreateClient() => Factory.CreateSignedInClient();

        public void Dispose() => Factory.Dispose();
    }

    [Collection(DatabaseCollection.Name)]
    public class TagEndpointTests : IClassFixture<TagDbFixture>
    {
        private readonly TagDbFixture _fx;

        public TagEndpointTests(TagDbFixture fx)
        {
            _fx = fx;
        }

        private record TagRow(int TagId, string Name, int UsageCount);

        [DbFact]
        public async Task GetAll_CountsLogEntriesPerTag()
        {
            int domainId = TestDatabase.Scalar(@"INSERT INTO ""Domains"" (""DomainName"", ""DomainStatus"") VALUES ('Domain', 'Active') RETURNING ""DomainId"";");
            int nodeId = TestDatabase.Scalar($@"INSERT INTO ""KnowledgeNodes"" (""Title"", ""Description"", ""ConfidenceLevel"", ""Status"", ""CreatedAt"", ""LastUpdated"", ""DomainId"") VALUES ('Node', 'Desc', 3, 'Learning', now(), now(), {domainId}) RETURNING ""Id"";");
            int usedTwice = TestDatabase.Scalar(@"INSERT INTO ""Tags"" (""Name"") VALUES ('count-two') RETURNING ""TagId"";");
            int unused = TestDatabase.Scalar(@"INSERT INTO ""Tags"" (""Name"") VALUES ('count-zero') RETURNING ""TagId"";");
            for (int i = 0; i < 2; i++)
            {
                int logId = TestDatabase.Scalar($@"INSERT INTO ""LogEntries"" (""NodeId"", ""EntryDate"", ""Title"", ""Content"") VALUES ({nodeId}, now(), 'Log', 'Body') RETURNING ""LogId"";");
                TestDatabase.Scalar($@"INSERT INTO ""LogEntryTags"" (""LogId"", ""TagId"") VALUES ({logId}, {usedTwice}) RETURNING ""LogId"";");
            }

            var response = await _fx.CreateClient().GetAsync("/kc/api/tags");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var tags = await response.Content.ReadFromJsonAsync<List<TagRow>>();

            Assert.Equal(2, tags!.Single(t => t.TagId == usedTwice).UsageCount);
            Assert.Equal(0, tags!.Single(t => t.TagId == unused).UsageCount);
        }

        [Fact]
        public async Task GetAll_InDemo_CountsDemoLogEntries()
        {
            var tags = await _fx.Factory.CreateDemoClient().GetFromJsonAsync<List<TagRow>>("/kc/api/tags");

            Assert.NotEmpty(tags!);
            Assert.All(tags!, tag => Assert.True(tag.UsageCount > 0));
        }
    }
}
