using Knowledge_Center_API.Models.Actions;
using Knowledge_Center_API.Models.Domains;
using Knowledge_Center_API.Models.KnowledgeNodes;
using Knowledge_Center_API.Models.Learn;
using Knowledge_Center_API.Models.LogEntries;
using Knowledge_Center_API.Models.Seasons;
using Knowledge_Center_API.Models.TagEntries;
using Knowledge_Center_API.Models.Tracking;
using Knowledge_Center_API.Services.Core;

namespace Knowledge_Center_API.DataAccess.Demo
{
    public static class DemoData
    {
        public static readonly List<Domain> Domains;
        public static readonly List<KnowledgeNode> KnowledgeNodes;
        public static readonly List<LogEntry> LogEntries;
        public static readonly List<Tags> Tags;
        public static readonly List<ActionItem> Actions;
        public static readonly List<LearnSession> LearnSessions;
        public static readonly List<LearnEntry> LearnEntries;
        public static readonly List<Season> Seasons;
        public static readonly Dictionary<int, List<SeasonDomain>> SeasonDomains;
        public static readonly List<TrackingSession> TrackingSessions;
        public static readonly List<TrackingCheckIn> TrackingCheckIns;

        static DemoData()
        {
            var now = AppClock.Now;

            string[] domainNames =
            {
                "Distributed Systems", "Machine Learning", "Web Security",
                "Compilers & Languages", "Databases", "DevOps & Infrastructure"
            };

            Domains = domainNames.Select((name, i) =>
            {
                bool archived = i == domainNames.Length - 1;
                var createdAt = now.AddDays(-200 + i * 15);

                return new Domain
                {
                    DomainId = i + 1,
                    DomainName = name,
                    DomainDescription = $"Notes and progress tracking for {name}.",
                    DomainStatus = archived ? "Inactive" : "Active",
                    CreatedAt = createdAt,
                    LastUsed = now.AddDays(-i * 3),
                    LastUpdated = now.AddDays(-i * 2),
                    IsArchived = archived,
                    ArchivedAt = archived ? now.AddDays(-10) : (DateTime?)null
                };
            }).ToList();

            Tags = new[]
            {
                "research", "reading", "practice", "review", "blocked", "milestone",
                "reference", "experiment", "tooling", "interview-prep",
                "certification", "side-project", "mentoring", "writing"
            }.Select((name, i) => new Tags { TagId = i + 1, Name = name }).ToList();

            string[] nodeTopics =
            {
                "Fundamentals", "Advanced Patterns", "Common Pitfalls", "Case Study",
                "Best Practices", "Architecture Overview", "Performance Tuning", "Troubleshooting Guide"
            };
            string[] nodeTypes = { "Concept", "Project" };
            string[] nodeStatuses = { "Exploring", "Learning", "Mastered" };

            KnowledgeNodes = new List<KnowledgeNode>();
            int nodeId = 1;
            foreach (var domain in Domains)
            {
                for (int t = 0; t < 4; t++)
                {
                    string topic = nodeTopics[(t + domain.DomainId) % nodeTopics.Length];
                    var createdAt = domain.CreatedAt.AddDays(5 + t * 12);
                    bool archived = domain.IsArchived && t == 0;

                    KnowledgeNodes.Add(new KnowledgeNode
                    {
                        Id = nodeId,
                        DomainId = domain.DomainId,
                        Title = $"{domain.DomainName}: {topic}",
                        NodeType = nodeTypes[nodeId % nodeTypes.Length],
                        Description = $"Notes covering {topic.ToLower()} for {domain.DomainName}.",
                        ConfidenceLevel = (nodeId % 5) + 1,
                        Status = nodeStatuses[nodeId % nodeStatuses.Length],
                        CreatedAt = createdAt,
                        LastUpdated = createdAt.AddDays(3 + (nodeId % 10)),
                        IsArchived = archived,
                        ArchivedAt = archived ? createdAt.AddDays(30) : (DateTime?)null
                    });

                    nodeId++;
                }
            }

            string[] logTemplates =
            {
                "Explored {0} in more depth today.",
                "Documented findings related to {0}.",
                "Hit a roadblock with {0} — need to revisit.",
                "Made solid progress on {0}.",
                "Refined my understanding of {0}.",
                "Paired with a colleague on {0}.",
                "Read a reference article about {0}.",
                "Wrote a summary of {0} for future reference."
            };

            LogEntries = new List<LogEntry>();
            int logId = 1;
            foreach (var node in KnowledgeNodes)
            {
                int entryCount = 2 + (node.Id % 5);
                for (int e = 0; e < entryCount; e++)
                {
                    var entryDate = node.CreatedAt.AddDays(2 + e * 4);
                    bool hasTitle = logId % 3 != 0;
                    string template = logTemplates[(node.Id + e) % logTemplates.Length];

                    var tags = new List<Tags> { Tags[logId % Tags.Count] };
                    if (logId % 4 == 0)
                        tags.Add(Tags[(logId + 3) % Tags.Count]);

                    LogEntries.Add(new LogEntry
                    {
                        LogId = logId,
                        NodeId = node.Id,
                        EntryDate = entryDate,
                        Title = hasTitle ? $"Session {e + 1}: {node.Title}" : null,
                        Content = string.Format(template, node.Title),
                        Tags = tags
                    });

                    logId++;
                }
            }

            string[] actionTemplates =
            {
                "Review source material for {0}",
                "Write summary notes for {0}",
                "Apply {0} to a real project",
                "Schedule a follow-up session on {0}",
                "Find a mentor to discuss {0}",
                "Build a small demo covering {0}"
            };

            Actions = new List<ActionItem>();
            int actionId = 1;
            foreach (var node in KnowledgeNodes)
            {
                int actionCount = 1 + (node.Id % 3);
                for (int a = 0; a < actionCount; a++)
                {
                    var createdAt = node.CreatedAt.AddDays(1 + a * 5);
                    bool completed = actionId % 5 < 2;
                    string template = actionTemplates[(node.Id + a) % actionTemplates.Length];

                    Actions.Add(new ActionItem
                    {
                        Id = actionId,
                        KnowledgeNodeId = node.Id,
                        ActionText = string.Format(template, node.Title),
                        Status = completed ? "Completed" : "Open",
                        CreatedAt = createdAt,
                        CompletedAt = completed ? createdAt.AddDays(3 + (actionId % 7)) : (DateTime?)null,
                        FollowUp = completed && actionId % 2 == 0
                            ? "Done. Worth revisiting once it has been used on something real."
                            : null
                    });

                    actionId++;
                }
            }

            // One Learn session filed under the first Databases node, showing each
            // entry type: note, question, code, follow-up and an open question.
            var learnNode = KnowledgeNodes.First(n => n.DomainId == 5);
            var learnStart = now.AddDays(-3);

            LearnSessions = new List<LearnSession>
            {
                new LearnSession
                {
                    SessionId = 1,
                    Title = "Postgres indexing basics",
                    Topic = "Databases",
                    NodeId = learnNode.Id,
                    NodeTitle = learnNode.Title,
                    CreatedAt = learnStart,
                    UpdatedAt = learnStart.AddHours(2)
                }
            };

            string[] learnSources =
            {
                "## B-tree indexes\nPostgres builds a **B-tree** index by default with `CREATE INDEX`. B-trees handle equality and range comparisons (`=`, `<`, `>`, `BETWEEN`).",
                "?? Does a composite index on `(a, b)` help a query that only filters on `b`?",
                "```sql\nCREATE INDEX idx_orders_customer_created\n    ON orders (customer_id, created_at);\n```",
                "@answers(2) Usually not much. A multicolumn B-tree is most efficient when the query constrains the *leading* column; filtering only on `b` means scanning the whole index.",
                "?? When is a partial index (`CREATE INDEX ... WHERE ...`) worth it over a full one?",
                "Next: run `EXPLAIN ANALYZE` on a query that filters only on `created_at` and compare the plan with one that filters on `customer_id`."
            };

            LearnEntries = learnSources.Select((source, i) => new LearnEntry
            {
                EntryId = i + 1,
                SessionId = 1,
                Position = (i + 1) * LearnService.PositionGap,
                Source = source,
                CreatedAt = learnStart.AddMinutes(i * 20),
                UpdatedAt = learnStart.AddMinutes(i * 20)
            }).ToList();

            LearnSourceParser.Annotate(LearnEntries);
            LearnSessions[0].EntryCount = LearnEntries.Count;
            LearnSessions[0].OpenQuestionCount = LearnEntries.Count(e => e.QuestionStatus == "open");

            // Three seasons: one ended (over the stretch where most demo logs
            // land), the active one (which picks up the Learn session above) and
            // a planned next one.
            var today = AppClock.Today;

            Seasons = new List<Season>
            {
                new Season
                {
                    SeasonId = 1,
                    Name = "Spring: Distributed Systems + ML",
                    Intention = "Get comfortable with consensus algorithms and train a first model end to end.",
                    Status = "Ended",
                    PlannedStart = today.AddDays(-190),
                    PlannedEnd = today.AddDays(-130),
                    StartedAt = now.AddDays(-190),
                    EndedAt = now.AddDays(-130),
                    Reflection = "Two focuses was the right call. Distributed Systems got most of the time; ML needed a clearer goal.",
                    CreatedAt = now.AddDays(-195),
                    UpdatedAt = now.AddDays(-130)
                },
                new Season
                {
                    SeasonId = 2,
                    Name = "Autumn: Databases + Compilers",
                    Intention = "Understand query planning well enough to read any EXPLAIN, and write a toy parser.",
                    Status = "Active",
                    PlannedStart = today.AddDays(-20),
                    PlannedEnd = today.AddDays(40),
                    StartedAt = now.AddDays(-20),
                    CreatedAt = now.AddDays(-25),
                    UpdatedAt = now.AddDays(-20)
                },
                new Season
                {
                    SeasonId = 3,
                    Name = "Winter: Machine Learning deep dive",
                    Status = "Planned",
                    PlannedStart = today.AddDays(40),
                    PlannedEnd = today.AddDays(100),
                    CreatedAt = now.AddDays(-5),
                    UpdatedAt = now.AddDays(-5)
                }
            };

            SeasonDomain Member(int domainId, string role, string? note = null) => new SeasonDomain
            {
                DomainId = domainId,
                DomainName = Domains.First(d => d.DomainId == domainId).DomainName,
                Role = role,
                Note = note,
                IsArchived = Domains.First(d => d.DomainId == domainId).IsArchived
            };

            SeasonDomains = new Dictionary<int, List<SeasonDomain>>
            {
                [1] = new() { Member(1, "Focus"), Member(2, "Focus"), Member(3, "Passive", "Covered at work") },
                [2] = new() { Member(5, "Focus"), Member(4, "Focus"), Member(3, "Passive", "Covered at work") },
                [3] = new() { Member(2, "Focus") }
            };

            foreach (var season in Seasons)
            {
                season.FocusCount = SeasonDomains[season.SeasonId].Count(m => m.Role == "Focus");
                season.PassiveCount = SeasonDomains[season.SeasonId].Count(m => m.Role == "Passive");
                SeasonService.ApplyDerivedFields(season, today);
            }

            // Tracking during the active season: daily tick-offs with some gaps
            // on two Focus nodes, a Focus node from the other Focus domain and a
            // Passive one, focus sessions on most ticked days, and a timer
            // running now.
            TrackingCheckIns = new List<TrackingCheckIn>();
            TrackingSessions = new List<TrackingSession>();
            int[] trackedNodeIds = { 17, 18, 13, 10 };
            int trackingSessionId = 1;

            for (int i = 0; i < trackedNodeIds.Length; i++)
            {
                var node = KnowledgeNodes.First(n => n.Id == trackedNodeIds[i]);
                var domain = Domains.First(d => d.DomainId == node.DomainId);

                for (int back = 18; back >= 1; back--)
                {
                    if ((back + i) % (i + 3) == 0) continue;
                    if (i == 3 && back % 2 == 0) continue;

                    var day = today.AddDays(-back);
                    TrackingCheckIns.Add(new TrackingCheckIn
                    {
                        NodeId = node.Id,
                        NodeTitle = node.Title,
                        DomainId = domain.DomainId,
                        DomainName = domain.DomainName,
                        Day = day,
                        CreatedAt = day.ToDateTime(new TimeOnly(20, 0))
                    });

                    if (back % 2 == 1 || i == 0)
                    {
                        var startedAt = day.ToDateTime(new TimeOnly(8 + i * 2, 30));
                        int focused = (25 - (back % 4)) * 60;
                        TrackingSessions.Add(new TrackingSession
                        {
                            SessionId = trackingSessionId++,
                            NodeId = node.Id,
                            NodeTitle = node.Title,
                            DomainId = domain.DomainId,
                            DomainName = domain.DomainName,
                            Status = "Completed",
                            PlannedMinutes = 25,
                            StartedAt = startedAt,
                            PausedSeconds = (25 * 60) - focused,
                            EndedAt = startedAt.AddMinutes(25),
                            FocusedSeconds = focused
                        });
                    }
                }
            }

            var timerNode = KnowledgeNodes.First(n => n.Id == trackedNodeIds[0]);
            TrackingSessions.Add(new TrackingSession
            {
                SessionId = trackingSessionId,
                NodeId = timerNode.Id,
                NodeTitle = timerNode.Title,
                DomainId = timerNode.DomainId,
                DomainName = Domains.First(d => d.DomainId == timerNode.DomainId).DomainName,
                Status = "Running",
                PlannedMinutes = 25,
                StartedAt = now.AddMinutes(-10)
            });
        }
    }
}
