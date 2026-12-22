using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

/// <summary>
/// An organization unit path as the asking module sends it: the same format as Organization's unit paths,
/// <c>/{rootId}/.../{unitId}</c> with 32 lowercase hex digit ids (the module references no Organization package). Refund
/// approvers are people who hold the approve permission in that unit or any unit above it.
/// </summary>
public static partial class UnitPathRules
{
    /// <summary>The longest path stored (about 15 levels).</summary>
    public const int MaxLength = 512;

    /// <summary>The scopes of the unit at <paramref name="path"/> and of all its ancestors, root first: <c>unit:{id}</c>; none without a path.</summary>
    public static IReadOnlyList<string> Scopes(string? path) =>
        string.IsNullOrEmpty(path) ? [] : [.. path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(id => $"unit:{id}")];

    /// <summary>The path to store: null when none was given; otherwise the trimmed path, which must be a unit path. Else a domain error.</summary>
    public static string? Require(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var text = path.Trim();
        if (text.Length > MaxLength || !Pattern().IsMatch(text))
            throw new DomainException("The unit path must look like /{root}/.../{unit}, each a 32 digit id, at most 512 characters.");
        return text;
    }

    [GeneratedRegex("^(/[0-9a-f]{32})+$")]
    private static partial Regex Pattern();
}
