using DataEngineering.Application;
using DataEngineering.Application.Operations;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

internal static class OperationsAccessAcceptance
{
    public static async Task PagedRunHistory()
    {
        using var h = await Harness.CreateAsync();
        var (visible, hidden) = await ProjectPipelines(h);
        var records = h.Get<IRunRepository>();
        var service = h.Get<RunAppService>();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 16; i++)
        {
            var pipeline = i % 4 == 0 ? hidden : visible;
            await records.SaveAsync(new RunRecord
            {
                PipelineId = pipeline.Id, PipelineName = pipeline.Name, AgentName = "Test_100%",
                Status = i % 2 == 0 ? RunStatus.Failed : RunStatus.Succeeded, QueuedAt = start.AddMinutes(i)
            });
        }

        var first = await service.HistoryPageAsync(null, null, "tEsT_100%", 0, 5);
        var second = await service.HistoryPageAsync(null, null, "tEsT_100%", 5, 5);
        var last = await service.HistoryPageAsync(null, null, "tEsT_100%", 10, 5);
        Assert.Equal(12, first.Total);
        Assert.Equal(12, second.Total);
        Assert.Equal(12, last.Total);
        var all = first.Items.Concat(second.Items).Concat(last.Items).ToList();
        Assert.Equal(12, all.Select(r => r.Id).Distinct().Count());
        Assert.True(all.All(r => r.PipelineId == visible.Id), "Only the member's project is visible.");
        Assert.True(all.Select(r => r.QueuedAt).SequenceEqual(all.Select(r => r.QueuedAt).OrderDescending()), "Newest records must stay first across pages.");
        Assert.Equal(4, (await service.HistoryPageAsync(null, RunStatus.Failed, null, 0, 5)).Total);
        Assert.Equal(0, (await service.HistoryPageAsync(hidden.Id, null, null, 0, 5)).Total);
    }

    public static async Task OrphanHistory()
    {
        using var h = await Harness.CreateAsync();
        var (visible, _) = await ProjectPipelines(h);
        var record = new RunRecord { PipelineId = visible.Id, Status = RunStatus.Queued };
        await h.Get<IRunRepository>().SaveAsync(record);
        var service = h.Get<RunAppService>();
        Assert.Equal(record.Id, (await service.GetAsync(record.Id)).Run.Id);
        var scope = h.Get<DataEngineering.Application.Platform.ProjectService>();
        Assert.True((await scope.PipelineFilterAsync())(visible.Id), "The current member can see the pipeline.");
        await h.Get<IPipelineRepository>().DeleteAsync(visible.Id);
        await Assert.Throws<NotFoundException>(() => service.GetAsync(record.Id));
        Assert.True(!(await scope.PipelineFilterAsync())(visible.Id), "Deleted design metadata must invalidate list visibility immediately.");
        await h.As(AppRole.Operator);
        await Assert.Throws<NotFoundException>(() => service.CancelAsync(record.Id));
        await h.As(AppRole.Administrator);
        Assert.Equal(record.Id, (await service.GetAsync(record.Id)).Run.Id);
        await service.CancelAsync(record.Id);
        Assert.Equal(RunStatus.Cancelled, (await service.GetAsync(record.Id)).Run.Status);
    }

    public static async Task NotificationHistory()
    {
        using var h = await Harness.CreateAsync();
        var (visible, hidden) = await ProjectPipelines(h);
        var log = h.Get<INotificationLog>();
        var runs = h.Get<IRunRepository>();
        var own = new RunRecord { PipelineId = visible.Id };
        var other = new RunRecord { PipelineId = hidden.Id };
        await runs.SaveAsync(own); await runs.SaveAsync(other);
        var origin = DateTimeOffset.UtcNow.AddMinutes(-10);
        var entries = new[]
        {
            new NotificationRecord { Subject = "owned historical", RunId = own.Id },
            new NotificationRecord { Subject = "shared", ScopeRecorded = true },
            new NotificationRecord { Subject = "owned project", ScopeRecorded = true, ProjectId = visible.ProjectId },
            new NotificationRecord { Subject = "restricted historical", RunId = other.Id },
            new NotificationRecord { Subject = "restricted project", ScopeRecorded = true, ProjectId = hidden.ProjectId },
            new NotificationRecord { Subject = "platform-wide" }
        };
        for (var i = 0; i < entries.Length; i++)
        {
            entries[i].At = origin.AddSeconds(i);
            await log.AddAsync(entries[i]);
        }
        var notifications = h.Get<NotificationAppService>();
        var full = await notifications.ListAsync();
        Assert.True(full.Select(n => n.Subject).SequenceEqual(new[] { "owned project", "shared", "owned historical" }), "Only visible notifications should be returned in time order.");
        Assert.Equal("owned project", (await notifications.ListAsync(1)).Single().Subject);
        await h.As(AppRole.Administrator);
        Assert.Equal(6, (await notifications.ListAsync()).Count);
    }

    public static async Task ChangeStreamDiagnostics()
    {
        using var h = await Harness.CreateAsync();
        var (visible, hidden) = await ProjectPipelines(h);
        var own = new Connection { Name = "Visible source", ProjectId = visible.ProjectId };
        var other = new Connection { Name = "Private source", ProjectId = hidden.ProjectId };
        var connections = h.Get<IConnectionRepository>();
        await connections.SaveAsync(own);
        await connections.SaveAsync(other);
        var store = h.Get<ChangeStreamStatus>();
        var service = h.Get<ChangeStreamService>();
        var at = DateTimeOffset.UtcNow;
        var legacy = new ChangeStreamCheck(at, [], ["unattributed legacy error"]);
        await store.SetAsync(legacy);
        Assert.Equal(0, (await service.LastAsync())!.Errors.Count);
        var scoped = new ChangeStreamCheck(at.AddMinutes(1), [], ["visible error", "private error"])
        {
            ErrorsByConnection = new Dictionary<Guid, string> { [own.Id] = "visible error", [other.Id] = "private error" }
        };
        await store.SetAsync(scoped);
        var result = (await service.LastAsync())!;
        Assert.Equal("visible error", result.Errors.Single());
        Assert.Equal(own.Id, result.ErrorsByConnection!.Keys.Single());
        await h.As(AppRole.Administrator);
        Assert.Equal(2, (await service.LastAsync())!.Errors.Count);
    }
    public static async Task LineageExportScope()
    {
        using var h = await Harness.CreateAsync();
        var (visible, hidden) = await ProjectPipelines(h);
        var lineage = h.Get<DataEngineering.Application.Governance.LineageExportService>();
        var own = await lineage.ExportAsync();
        Assert.True(own.Contains(visible.Name) && !own.Contains(hidden.Name), "A member's NDJSON export must contain only visible jobs.");
        Assert.Equal(1, own.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        await h.As(AppRole.Administrator);
        var all = await lineage.ExportAsync();
        Assert.True(all.Contains(visible.Name) && all.Contains(hidden.Name), "An administrator without project focus sees the tenant's jobs.");
    }
    public static async Task AttentionScope()
    {
        using var h = await Harness.CreateAsync();
        var (visible, hidden) = await ProjectPipelines(h);
        var pipelines = h.Get<IPipelineRepository>();
        foreach (var pipeline in new[] {visible, hidden})
        {
            pipeline.PendingDeploy = new DeployRequest { Version = 1, RequestedBy = "Engineering" };
            await pipelines.SaveAsync(pipeline);
        }
        var connections = h.Get<IConnectionRepository>();
        var own = new Connection { Name = "Member source", ProjectId = visible.ProjectId };
        var other = new Connection { Name = "Private source", ProjectId = hidden.ProjectId };
        await connections.SaveAsync(own); await connections.SaveAsync(other);
        var queryStore = h.Get<IApprovedQueryRepository>();
        await queryStore.SaveAsync(new ApprovedQuery { Name = "Member question", ConnectionId = own.Id });
        await queryStore.SaveAsync(new ApprovedQuery { Name = "Private question", ConnectionId = other.Id });
        await h.Get<ChangeStreamStatus>().SetAsync(new ChangeStreamCheck(DateTimeOffset.UtcNow,
            [new(other.Id, other.Name, "dataforge_private", null, null, ChangeStreamService.Orphan, 20, false, "")], []));
        AttentionService.Invalidate();
        var result = await h.Get<AttentionService>().ListAsync();
        Assert.Equal(visible.Name, result.Single(i => i.Area == "Deploy approval").Title);
        Assert.Equal("Member question", result.Single(i => i.Area == "Query approval").Title);
        Assert.True(!result.Any(i => i.Area == "Replication slot"), "Private slot details must not appear on the attention board.");
    }
    public static async Task ReportingWindows()
    {
        using var h = await Harness.CreateAsync();
        var (pipeline, _) = await ProjectPipelines(h);
        await h.As(AppRole.Administrator);
        var history = h.Get<IRunRepository>();
        var now = DateTimeOffset.UtcNow;
        // One long queue entered the execution window. A second run still belongs to the previous window.
        await history.SaveAsync(new RunRecord { PipelineId = pipeline.Id, QueuedAt = now.AddDays(-30),
            StartedAt = now.AddDays(-1), EndedAt = now.AddDays(-1).AddMinutes(3), Status = RunStatus.Succeeded });
        await history.SaveAsync(new RunRecord { PipelineId = pipeline.Id, QueuedAt = now.AddDays(-31),
            StartedAt = now.AddDays(-8), EndedAt = now.AddDays(-8).AddMinutes(2), Status = RunStatus.Failed });
        await history.SaveAsync(new RunRecord { PipelineId = pipeline.Id, QueuedAt = now.AddDays(-2),
            EndedAt = now.AddDays(-2).AddMinutes(1), Status = RunStatus.Cancelled });
        var weekly = await h.Get<ValidationService>().ReportAsync(7);
        Assert.Equal(2, weekly.Runs);
        Assert.Equal(1, weekly.Succeeded);
        Assert.Equal(1, weekly.Cancelled);
        Assert.Equal(0, weekly.Failed);
        Assert.Equal(1, (await h.Get<CostService>().ReportAsync(7)).TotalRuns);
        Assert.Equal(3, (await h.Get<ValidationService>().ReportAsync(30)).Runs);
        Assert.Equal(2, (await h.Get<CostService>().ReportAsync(30)).TotalRuns);
    }
    private static async Task<(PipelineDefinition Visible, PipelineDefinition Hidden)> ProjectPipelines(Harness h)
    {
        var viewer = await h.As(AppRole.Viewer);
        var own = new Project { Name = "Visible project", Members = [new ProjectMember { UserId = viewer.Id, Role = ProjectRole.Viewer }] };
        var other = new Project { Name = "Other project" };
        var projects = h.Get<IProjectRepository>();
        await projects.SaveAsync(own); await projects.SaveAsync(other);
        var visible = new PipelineDefinition { Name = "Visible pipeline", ProjectId = own.Id };
        var hidden = new PipelineDefinition { Name = "Other pipeline", ProjectId = other.Id };
        var pipelines = h.Get<IPipelineRepository>();
        await pipelines.SaveAsync(visible); await pipelines.SaveAsync(hidden);
        return (visible, hidden);
    }
}
