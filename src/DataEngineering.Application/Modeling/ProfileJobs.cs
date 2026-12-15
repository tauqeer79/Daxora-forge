using DataEngineering.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DataEngineering.Application.Modeling;

public sealed class ProfileJob
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid OwnerId { get; init; }
    public Guid ConnectionId { get; init; }
    public List<string> Paths { get; init; } = [];
    public long? MaxRows { get; init; }
    public List<Guid> ProfileIds { get; init; } = [];
    public RunStatus Status { get; set; } = RunStatus.Queued;
    public DateTimeOffset Submitted { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LeaseUntil { get; set; }
    public Guid Lease { get; set; }
    public int Attempts { get; set; }
    public string? ModelName { get; init; }
    public string ModelDescription { get; init; } = "";
    public List<ObjectRef> ModelObjects { get; init; } = [];
    public bool Reprofile { get; init; }
    public Guid? ModelId { get; set; }
    public string Error { get; set; } = "";
}

public interface IProfileJobStore
{
    Task SaveAsync(ProfileJob job, CancellationToken ct);
    Task<ProfileJob?> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<ProfileJob>> ListAsync(Guid owner, CancellationToken ct);
    Task<ProfileJob?> ChangeAsync(Func<IReadOnlyCollection<ProfileJob>, ProfileJob?> change, CancellationToken ct);
}

public sealed class ProfileJobs(IProfileJobStore jobs, ProfilingAppService profiler, ModelAppService models, IProfileStore profiles, AccessGuard guard)
{
    public async Task<ProfileJob> SubmitAsync(Guid connectionId, IReadOnlyList<string> paths, long? maxRows, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        if (paths.Count is 0 or > 50 || paths.Any(string.IsNullOrWhiteSpace) || maxRows <= 0 || connectionId == Guid.Empty)
            throw new ValidationException("Select a source and one to fifty objects with a positive sample size or all rows.");
        var job = new ProfileJob { OwnerId = user.Id, ConnectionId = connectionId, Paths = paths.Distinct(StringComparer.Ordinal).ToList(), MaxRows = maxRows };
        await jobs.SaveAsync(job,ct);
        return job;
    }

    public async Task<ProfileJob> SubmitModelAsync(string name, string description, IReadOnlyList<ObjectRef> objects,
        long? maxRows, bool reprofile, CancellationToken ct = default)
    {
        var user=await guard.RequireAsync(Permission.ManagePipelines,ct);
        if (string.IsNullOrWhiteSpace(name) || objects.Count is 0 or > 50 || objects.Any(o=>o.ConnectionId==Guid.Empty || string.IsNullOrWhiteSpace(o.Path))
            || objects.Select(o=>o.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=objects.Count || maxRows<=0)
            throw new ValidationException("Choose a model name and one to fifty distinct objects.");
        var job=new ProfileJob { OwnerId=user.Id, ModelName=name.Trim(), ModelDescription=description, ModelObjects=objects.ToList(),
            Paths=objects.Select(o=>o.Path).ToList(), MaxRows=maxRows, Reprofile=reprofile };
        await jobs.SaveAsync(job,ct);
        return job;
    }

    public async Task<IReadOnlyList<ProfileJob>> MineAsync(CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ViewPipelines,ct);
        return await jobs.ListAsync(user.Id,ct);
    }

    public async Task CancelAsync(Guid id,CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines,ct);
        await jobs.ChangeAsync(all => {
            var job=all.SingleOrDefault(j=>j.Id==id && j.OwnerId==user.Id) ?? throw new NotFoundException("Profiling job unavailable.");
            if (job.Status is RunStatus.Queued or RunStatus.Running) job.Status=RunStatus.Cancelled;
            return job;
        },ct);
    }

    internal async Task<bool> ProcessNextAsync(DateTimeOffset now, CancellationToken ct)
    {
        var job = await jobs.ChangeAsync(all => {
            var j=all.Where(x=>x.Status==RunStatus.Queued || x.Status==RunStatus.Running && x.LeaseUntil<=now)
                .OrderBy(x=>x.Submitted).FirstOrDefault();
            if(j is null) return null;
            if(j.Attempts>=3) { j.Status=RunStatus.Failed; j.Error="The profiling worker lost three consecutive leases."; return j; }
            j.Status=RunStatus.Running;
            j.Lease=Guid.NewGuid();
            j.LeaseUntil=now.AddMinutes(1);
            j.Attempts++;
            return j;
        },ct);
        if(job is null) return false;
        if(job.Status==RunStatus.Failed) return true;
        async Task<ProfileJob?> Update(Action<ProfileJob> change, CancellationToken token) =>
            await jobs.ChangeAsync(all => {
                var current=all.SingleOrDefault(x=>x.Id==job.Id && x.Status==RunStatus.Running && x.Lease==job.Lease);
                if(current is null) return null;
                change(current);
                return current;
            },token);
        using var work=CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var watch=CancellationTokenSource.CreateLinkedTokenSource(ct);
        async Task Monitor()
        {
            try
            {
                using var timer=new PeriodicTimer(TimeSpan.FromSeconds(5));
                while(await timer.WaitForNextTickAsync(watch.Token))
                    if(await Update(j=>j.LeaseUntil=DateTimeOffset.UtcNow.AddMinutes(1),watch.Token) is null) { work.Cancel(); break; }
            }
            catch(OperationCanceledException) when(watch.IsCancellationRequested) { }
            catch { work.Cancel(); throw; }
        }
        var monitor=Monitor();
        try
        {
            using var actor=ActingUser.Use(job.OwnerId,false);
            if(job.ModelName is not null && job.ProfileIds.Count==job.Paths.Count)
            {
                var model=await models.CreateCheckpointedAsync(job.ModelName,job.ModelDescription,job.ModelObjects,job.Id,job.ProfileIds,work.Token);
                await Update(j=>{ j.Status=RunStatus.Succeeded; j.ModelId=model.Id; j.LeaseUntil=null; j.Error=""; },ct);
                return true;
            }
            var index=job.ProfileIds.Count;
            var path=job.Paths[index];
            var connection=job.ModelName is null ? job.ConnectionId : job.ModelObjects[index].ConnectionId;
            var profile=job.ModelName is not null && !job.Reprofile ? await profiles.FindAsync(connection,path,work.Token) : null;
            profile ??= (await profiler.ProfileAsync(connection,[path],job.MaxRows,work.Token)).Single();
            await Update(j=>{
                j.ProfileIds.Add(profile.Id);
                j.Status=j.ProfileIds.Count==j.Paths.Count && j.ModelName is null ? RunStatus.Succeeded : RunStatus.Queued;
                j.Attempts=0;
                j.LeaseUntil=null;
                j.Error="";
            },ct);
        }
        catch(OperationCanceledException) when(work.IsCancellationRequested) { ct.ThrowIfCancellationRequested(); }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            await Update(j=>{
                j.Status=j.Attempts>=3 || ex is AccessDeniedException or NotFoundException ? RunStatus.Failed : RunStatus.Queued;
                j.Error=ex.Message;
                j.LeaseUntil=null;
            },ct);
        }
        finally { watch.Cancel(); await monitor; }
        return true;
    }
}

public sealed class ProfileJobWorker(IServiceScopeFactory scopes, ITenantDirectory tenants, ILogger<ProfileJobWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            bool processed=false;
            try
            {
                foreach(var tenant in (await tenants.ListAsync(stoppingToken)).Where(t=>t.IsActive))
                using(TenantContext.Use(tenant.Id))
                using(var scope=scopes.CreateScope())
                    processed |= await scope.ServiceProvider.GetRequiredService<ProfileJobs>().ProcessNextAsync(DateTimeOffset.UtcNow,stoppingToken);
            }
            catch(Exception ex) when(ex is not OperationCanceledException) { logger.LogError(ex,"Profiling queue unavailable"); }
            if(!processed) await Task.Delay(TimeSpan.FromSeconds(5),stoppingToken);
        }
    }
}
