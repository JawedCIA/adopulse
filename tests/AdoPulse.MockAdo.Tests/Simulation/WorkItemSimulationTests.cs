using System.Diagnostics;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

public sealed class WorkItemSimulationTests
{
    private static readonly string[] _types = ["Bug", "Task", "User Story", "Feature", "Epic", "Test Case"];

    private static SimulationEngine Engine(ScenarioDefinition scenario, params ISimulationStep[] steps)
    {
        var engine = new SimulationEngine(new ManualTimeProvider(), steps);
        engine.Load(scenario);
        return engine;
    }

    private static ScenarioDefinition Scenario(int count = 100, double attachmentRate = 0.1, double createdPerHour = 6, double changesPerHour = 30, int seed = 42) =>
        ScenarioLoader.Parse(TestScenarios.With(json =>
        {
            json["seed"] = seed;
            json["collections"]![0]!["workItems"] = new System.Text.Json.Nodes.JsonObject
            {
                ["count"] = count,
                ["attachmentRate"] = attachmentRate,
                ["createdPerHour"] = createdPerHour,
                ["changesPerHour"] = changesPerHour,
            };
        }));

    private static WorkItemStore Store(SimulationEngine engine) => engine.Current.Collections[0].WorkItems;

    [Fact]
    public void Seed_data_covers_the_six_types_with_realistic_state_distributions()
    {
        var items = Store(Engine(ScenarioCatalog.Load("default"))).Items;

        Assert.Equal(3000, items.Count);
        Assert.Equal(_types.Order(), items.Select(item => item.Type).Distinct().Order());
        foreach (var type in WorkItemProcess.Types)
        {
            var ofType = items.Where(item => item.Type == type.Name).ToList();
            Assert.InRange(ofType.Count / (double)items.Count, type.Mix / 100.0 - 0.04, type.Mix / 100.0 + 0.04);
            var total = type.Distribution.Sum(entry => entry.Weight);
            foreach (var (state, weight) in type.Distribution)
            {
                var share = ofType.Count(item => item.State == state) / (double)ofType.Count;
                Assert.InRange(share, weight / (double)total - 0.1, weight / (double)total + 0.1);
            }
            Assert.All(ofType, item => Assert.Contains(item.State, type.Distribution.Select(entry => entry.State)));
        }
    }

    [Fact]
    public void Seeded_states_are_agile_process_states_of_each_type()
    {
        string[] expected =
        [
            "Bug: Active, Closed, New, Resolved",
            "Epic: Active, Closed, New, Removed",
            "Feature: Active, Closed, New, Removed",
            "Task: Active, Closed, New, Removed",
            "Test Case: Closed, Design, Ready",
            "User Story: Active, Closed, New, Removed, Resolved",
        ];

        var items = Store(Engine(ScenarioCatalog.Load("default"))).Items;

        Assert.Equal(expected, items.GroupBy(item => item.Type).OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(item => item.State).Distinct().Order(StringComparer.Ordinal))}"));
    }

    [Fact]
    public void Seeded_history_leads_to_each_state_in_workflow_order()
    {
        var engine = Engine(Scenario(count: 2000, attachmentRate: 0.3));
        var now = engine.Current.Now;

        var items = Store(engine).Items;

        Assert.Equal(Enumerable.Range(1, 2000), items.Select(item => item.Id));
        Assert.True(items.Zip(items.Skip(1)).All(pair => pair.First.CreatedDate <= pair.Second.CreatedDate), "ids rise with creation time");
        Assert.InRange(items[0].CreatedDate, now - WorkItemSeeder.History, now - WorkItemSeeder.History + TimeSpan.FromDays(1));
        Assert.All(items, item =>
        {
            var type = WorkItemProcess.Find(item.Type);
            Assert.Equal(Enumerable.Range(1, item.Rev), item.Revisions.Select(revision => revision.Rev));
            Assert.Equal(type.FirstState, item.Revisions[0].State);
            Assert.Null(item.Revisions[0].Attachment);
            Assert.True(item.Revisions.Zip(item.Revisions.Skip(1)).All(pair => pair.First.ChangedDate <= pair.Second.ChangedDate));
            Assert.InRange(item.ChangedDate, item.CreatedDate, item.CreatedDate + WorkItemSeeder.ActivityWindow);
            Assert.True(item.ChangedDate <= now);
            Assert.All(item.Revisions.Skip(1), revision => Assert.True(revision.State is null ^ revision.Attachment is null));
            var states = item.Revisions.Where(revision => revision.State is not null).Select(revision => revision.State!).ToList();
            Assert.Equal(item.State == type.RemovedState ? [type.FirstState, item.State] : [.. type.Path.Take(type.Path.IndexOf(item.State) + 1)], states);
            Assert.InRange(item.AttachedFileCount, 0, WorkItemSeeder.MaxSeededAttachments);
        });
        Assert.InRange(items.Count(item => item.AttachedFileCount > 0) / 2000.0, 0.25, 0.35);
    }

    [Fact]
    public void Seeded_attachments_have_unique_ids_and_are_uploaded_before_they_are_attached()
    {
        var store = Store(Engine(Scenario(count: 1000, attachmentRate: 0.5)));

        var attached = store.Items.SelectMany(item => item.Revisions.Where(revision => revision.Attachment is not null)).ToList();

        Assert.NotEmpty(attached);
        Assert.Equal(Enumerable.Range(1, attached.Count), attached.Select(revision => revision.Attachment!.Id).Order());
        Assert.Equal(attached.Count + 1, store.NextAttachmentId);
        Assert.All(attached, revision =>
        {
            var file = revision.Attachment!;
            Assert.InRange(revision.ChangedDate - file.ResourceCreatedDate, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(120));
            Assert.True(file.ResourceModifiedDate <= file.ResourceCreatedDate);
            Assert.InRange(file.Size, 1024, 4 * 1024 * 1024);
            Assert.NotEqual(Guid.Empty, file.FileId);
        });
    }

    [Fact]
    public void The_first_project_holds_the_most_work_items()
    {
        var engine = Engine(ScenarioCatalog.Load("large"));

        var perProject = Store(engine).Items.GroupBy(item => item.ProjectName).ToDictionary(group => group.Key, group => group.Count());

        Assert.Equal(10, perProject.Count);
        Assert.Equal("Platform", perProject.MaxBy(pair => pair.Value).Key);
        Assert.True(perProject["Platform"] > 20_000, $"Platform has {perProject["Platform"]} work items; a whole-project query must exceed 20,000.");
        Assert.All(engine.Current.Collections[0].Projects, project =>
            Assert.Equal(project.Id, Store(engine).Items.First(item => item.ProjectName == project.Name).ProjectId));
    }

    [Fact]
    public void Same_seed_gives_the_same_work_items_and_other_sequences_do_not_shift()
    {
        var first = Engine(Scenario(seed: 7), new AgentJobStep(), new WorkItemStep());
        var second = Engine(Scenario(seed: 7), new AgentJobStep(), new WorkItemStep());
        var withoutWorkItems = Engine(Scenario(count: 0, createdPerHour: 0, changesPerHour: 0, seed: 7), new AgentJobStep());

        first.Advance(TimeSpan.FromHours(6));
        second.Advance(TimeSpan.FromHours(6));
        withoutWorkItems.Advance(TimeSpan.FromHours(6));

        Assert.Equal(Describe(Store(first)), Describe(Store(second)));
        Assert.Equal(first.Current.Collections[0].Pools.SelectMany(pool => pool.Jobs),
            withoutWorkItems.Current.Collections[0].Pools.SelectMany(pool => pool.Jobs));
        Assert.Equal(first.Current.Collections[0].Pools.SelectMany(pool => pool.Agents),
            withoutWorkItems.Current.Collections[0].Pools.SelectMany(pool => pool.Agents));
    }

    [Fact]
    public void Different_seeds_give_different_work_items()
    {
        Assert.NotEqual(Describe(Store(Engine(Scenario(seed: 1)))), Describe(Store(Engine(Scenario(seed: 2)))));
    }

    [Fact]
    public void Work_items_are_created_changed_and_given_attachments_over_time()
    {
        var engine = Engine(Scenario(count: 200, attachmentRate: 0.2, createdPerHour: 12, changesPerHour: 60), new WorkItemStep());
        var start = engine.Current.Now;

        engine.Advance(TimeSpan.FromHours(4));

        var items = Store(engine).Items;
        var created = items.Where(item => item.CreatedDate > start).ToList();
        var newRevisions = items.SelectMany(item => item.Revisions.Skip(1)).Where(revision => revision.ChangedDate > start).ToList();
        Assert.InRange(created.Count, 25, 75);
        Assert.Equal(Enumerable.Range(201, created.Count), created.Select(item => item.Id));
        Assert.All(created, item => Assert.Equal(WorkItemProcess.Find(item.Type).FirstState, item.Revisions[0].State));
        Assert.InRange(newRevisions.Count, 120, 260);
        Assert.Contains(newRevisions, revision => revision.State is not null);
        var attachments = newRevisions.Where(revision => revision.Attachment is not null).ToList();
        Assert.InRange(attachments.Count, 15, 90);
        Assert.All(attachments, revision => Assert.True(revision.Attachment!.ResourceCreatedDate < revision.ChangedDate));
        Assert.Equal(items.Sum(item => item.AttachedFileCount) + 1, Store(engine).NextAttachmentId);
    }

    [Fact]
    public void State_changes_move_one_step_forward_and_finished_items_stay_finished()
    {
        var engine = Engine(Scenario(count: 300, attachmentRate: 0, createdPerHour: 0, changesPerHour: 200), new WorkItemStep());
        var before = Store(engine).Items;

        engine.Advance(TimeSpan.FromHours(3));

        var after = Store(engine).Items;
        Assert.Equal(before.Count, after.Count);
        var changed = 0;
        for (var index = 0; index < before.Count; index++)
        {
            var type = WorkItemProcess.Find(before[index].Type);
            var states = after[index].Revisions.Skip(before[index].Rev).Select(revision => revision.State).ToList();
            var current = before[index].State;
            foreach (var state in states)
            {
                Assert.Equal(type.Next(current), state);
                current = state!;
                changed++;
            }
        }
        Assert.True(changed >= 20, $"Only {changed} state changes happened.");
    }

    [Fact]
    public void Changes_go_to_recent_work_items()
    {
        var engine = Engine(Scenario(count: 1000, attachmentRate: 1, createdPerHour: 0, changesPerHour: 100), new WorkItemStep());
        var start = engine.Current.Now;

        engine.Advance(TimeSpan.FromHours(2));

        var changedIds = Store(engine).Items.Where(item => item.ChangedDate > start).Select(item => item.Id).ToList();
        Assert.NotEmpty(changedIds);
        Assert.All(changedIds, id => Assert.True(id > 800, $"Work item {id} is not among the newest fifth."));
    }

    [Fact]
    public void A_step_with_nothing_to_do_returns_the_same_state()
    {
        var engine = Engine(Scenario(createdPerHour: 0, changesPerHour: 0));
        var state = engine.Current with { Now = engine.Current.Now.AddSeconds(5), Step = 1 };

        var next = new WorkItemStep().Apply(state, new SimulationRandom(1));

        Assert.Same(state, next);
    }

    [Fact]
    public void Work_items_do_not_use_the_shared_random_source()
    {
        var engine = Engine(Scenario(createdPerHour: 500, changesPerHour: 500));
        var state = engine.Current with { Now = engine.Current.Now.AddSeconds(5), Step = 1 };
        var shared = new SimulationRandom(99);

        new WorkItemStep().Apply(state, shared);

        Assert.Equal(new SimulationRandom(99).NextUInt64(), shared.NextUInt64());
    }

    [Fact]
    public void Large_scenario_work_items_load_and_advance_a_full_week_quickly()
    {
        // The agent step has its own one-week timing test (F-012); this one bounds what work items add.
        var load = Stopwatch.StartNew();
        var engine = Engine(ScenarioCatalog.Load("large"), new WorkItemStep());
        load.Stop();
        var before = Store(engine).Items.Count;
        var advance = Stopwatch.StartNew();

        engine.Advance(TimeSpan.FromDays(7));

        advance.Stop();
        Assert.Equal(7 * 24 * 60 * 12, engine.Current.Step);
        Assert.InRange(Store(engine).Items.Count - before, 6000, 7500);
        Assert.True(load.Elapsed < TimeSpan.FromSeconds(20), $"Loading the large scenario took {load.Elapsed.TotalSeconds:F1} s.");
        Assert.True(advance.Elapsed < TimeSpan.FromSeconds(20), $"A one-week advance of the work items took {advance.Elapsed.TotalSeconds:F1} s.");
    }

    [Theory]
    [InlineData("count", -1, "workItems.count")]
    [InlineData("count", 500001, "workItems.count")]
    [InlineData("createdPerHour", -1, "workItems.createdPerHour")]
    [InlineData("changesPerHour", 10001, "workItems.changesPerHour")]
    public void Scenario_work_item_values_are_validated(string field, double value, string path)
    {
        var json = TestScenarios.With(scenario => scenario["collections"]![0]!["workItems"]![field] = value);

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.Contains(error.Errors, message => message.StartsWith($"collections[0].{path}:", StringComparison.Ordinal));
    }

    private static List<string> Describe(WorkItemStore store) =>
        [.. store.Items.Select(item => $"{item.Id} {item.ProjectName} {item.Type} {item.State} {item.Rev} {item.CreatedDate:O} {item.ChangedDate:O} {item.AttachedFileCount}")];
}
