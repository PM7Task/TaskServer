using SmartHire.Application.Candidates;

namespace SmartHire.Api.Candidates;

internal static class CandidateQueryParameters
{
    public static CandidateSort? ParseSort(string? sort) => sort switch
    {
        null or "-createdAt" => CandidateSort.Recent,
        "createdAt" => CandidateSort.Oldest,
        "name" => CandidateSort.Name,
        "-name" => CandidateSort.NameDescending,
        _ => null
    };
}
