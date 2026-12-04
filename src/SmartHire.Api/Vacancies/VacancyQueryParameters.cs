using System.Text.Json;
using SmartHire.Application.Vacancies;

namespace SmartHire.Api.Vacancies;

internal static class VacancyQueryParameters
{
    public static bool TryParse<T>(string? input, out T? value) where T : struct, Enum
    {
        value = null;
        if (input is null)
        {
            return true;
        }

        if (!Enum.TryParse<T>(input, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed)
            || !string.Equals(JsonNamingPolicy.CamelCase.ConvertName(parsed.ToString()), input, StringComparison.Ordinal))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    public static PublicVacancySort? ParseSort(string? sort) => sort switch
    {
        null or "-updatedAt" => PublicVacancySort.Recent,
        "updatedAt" => PublicVacancySort.Oldest,
        "title" => PublicVacancySort.Title,
        "-title" => PublicVacancySort.TitleDescending,
        _ => null
    };
}
