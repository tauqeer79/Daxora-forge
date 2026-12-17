using DataEngineering.Application.Modeling;

namespace DataEngineering.Infrastructure.Storage;

public sealed class ProfileJobStore(MetadataOptions options) : IProfileJobStore
{
    private readonly JsonCollection<ProfileJob> jobs = new(Path.Combine(options.MetadataPath,"profile-jobs.json"),j=>j.Id,options);
    public Task SaveAsync(ProfileJob job,CancellationToken ct) => jobs.UpsertAsync(job,ct);
    public Task<ProfileJob?> GetAsync(Guid id,CancellationToken ct) => jobs.GetAsync(id,ct);
    public Task<IReadOnlyList<ProfileJob>> ListAsync(Guid owner,CancellationToken ct) =>
        jobs.PickAsync(all=>all.Where(j=>j.OwnerId==owner && !j.CatalogOnly).OrderByDescending(j=>j.Submitted).Take(30),ct);
    public Task<ProfileJob?> ChangeAsync(Func<IReadOnlyCollection<ProfileJob>,ProfileJob?> change,CancellationToken ct) => jobs.MutateAsync(change,ct);
}
