using DataEngineering.Domain;

namespace DataEngineering.Application.Code;

/// <summary>Who may write Python. Code an administrator saved can be run and previewed by anyone allowed to run pipelines.</summary>
public static class PythonPolicy
{
    public const string Refusal = "Only administrators can add or change Python code. Ask an administrator, or change this in Admin › Runtime Settings › Python.";

    public static bool MayAuthor(PythonSettings py, AppUser? user) => !py.AdministratorsOnly || user?.Role == AppRole.Administrator;

    /// <summary>True when every enabled Python step in <paramref name="now"/> has the same code as the step with the same id in <paramref name="saved"/>.</summary>
    public static bool Unchanged(IEnumerable<StepDefinition> now, IEnumerable<StepDefinition>? saved)
    {
        var before = (saved ?? []).Where(s => s.Kind == StepKind.Python).ToDictionary(s => s.Id, s => Norm(s.Code));
        return now.Where(s => s.Kind == StepKind.Python && s.Enabled).All(s => before.TryGetValue(s.Id, out var code) && code == Norm(s.Code));
    }

    public static bool Unchanged(IEnumerable<NotebookCell> now, IEnumerable<NotebookCell>? saved)
    {
        var before = (saved ?? []).Where(c => c.Kind == NotebookCellKind.Python).ToDictionary(c => c.Id, c => Norm(c.Source));
        return now.Where(c => c.Kind == NotebookCellKind.Python).All(c => before.TryGetValue(c.Id, out var code) && code == Norm(c.Source));
    }

    private static string Norm(string? code) => (code ?? "").Replace("\r\n", "\n").TrimEnd();
}
