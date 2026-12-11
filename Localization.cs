global using static TabulaImperi.Localization;

using System.Globalization;

namespace TabulaImperi;

internal static class Localization
{
    internal const string English = "en";
    internal const string Italian = "it";
    private static volatile CultureInfo culture = CultureInfo.GetCultureInfo("en-US");

    internal static CultureInfo AppCulture => culture;
    internal static bool IsItalian => AppCulture.TwoLetterISOLanguageName == Italian;

    internal static string InitialLanguage(string? savedLanguage, string windowsLanguage, Func<bool> chooseItalian)
        => savedLanguage is English or Italian ? savedLanguage
            : windowsLanguage == Italian && chooseItalian() ? Italian : English;

    internal static void UseLanguage(string? language)
        => culture = CultureInfo.GetCultureInfo(language == Italian ? "it-IT" : "en-US");

    internal static string T(string english, string italian) => IsItalian ? italian : english;

    internal static string T(string english, string italian, params object?[] values)
    {
        var current = AppCulture;
        return string.Format(current, current.TwoLetterISOLanguageName == Italian ? italian : english, values);
    }

    internal static string SoftwareLabel(string software) => software switch
    {
        "Altro" => T("Other", "Altro"),
        "Personalizzato" => T("Custom", "Personalizzato"),
        _ => software
    };
}
