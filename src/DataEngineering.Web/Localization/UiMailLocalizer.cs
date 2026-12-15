using System.Globalization;
using DataEngineering.Application;
using DataEngineering.Application.Pipelines;
using DataEngineering.Domain;

namespace DataEngineering.Web.Localization;

/// <summary>E-mails in the organisation's language, from the same translations as the screens.</summary>
public sealed class UiMailLocalizer : IMailLocalizer
{
    sealed class Restore(CultureInfo culture, CultureInfo ui) : IDisposable
    {
        public void Dispose() { CultureInfo.CurrentCulture = culture; CultureInfo.CurrentUICulture = ui; }
    }

    public IDisposable Use(string? language)
    {
        var back = new Restore(CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        var lang = UiLanguages.Get(language);
        // Only languages with translations; dates and numbers in e-mails stay Gregorian with Latin digits (ar-AE).
        var culture = CultureInfo.GetCultureInfo(lang.Available ? lang.CultureName : "en-GB");
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        return back;
    }

    public string T(string english) => UiText.Tr(english);
    public string F(string englishFormat, params object?[] args) => UiText.F(englishFormat, args);
    public string Sentence(ExplainPoint point) => UiText.Sentence(point);
    public bool RightToLeft => UiText.RightToLeft;
    public string Language => UiText.Lang;
}
