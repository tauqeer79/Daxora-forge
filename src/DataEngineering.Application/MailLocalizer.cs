using System.Globalization;

namespace DataEngineering.Application;

/// <summary>
/// Words e-mails in the organisation's language (Organisation › Interface language). The web app supplies the
/// translations; without it (or for English) texts stay as written. Technical details — errors, ids, names — are never translated.
/// </summary>
public interface IMailLocalizer
{
    /// <summary>Switches to a language for the e-mail being written; dispose to switch back.</summary>
    IDisposable Use(string? language);
    string T(string english);
    string F(string englishFormat, params object?[] args);
    /// <summary>A run-explanation sentence (durations worded per language).</summary>
    string Sentence(Pipelines.ExplainPoint point);
    bool RightToLeft { get; }
    /// <summary>The language now in use ("en", "ar").</summary>
    string Language { get; }
}

public sealed class EnglishMail : IMailLocalizer
{
    sealed class Nothing : IDisposable { public void Dispose() { } }
    public IDisposable Use(string? language) => new Nothing();
    public string T(string english) => english;
    public string F(string englishFormat, params object?[] args) => string.Format(CultureInfo.InvariantCulture, englishFormat, args);
    public string Sentence(Pipelines.ExplainPoint point) => point.Text;
    public bool RightToLeft => false;
    public string Language => "en";
}
