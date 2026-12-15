using System.Security.Claims;
using System.Text.RegularExpressions;

namespace IBeam.Identity.Models;

/// <summary>
/// Restrictions are ceilings on an API credential: what it may never reach, whatever it is granted.
/// IBeam owns their structure and how they combine; the app owns what each dimension and value means
/// and enforces the resolved ceiling on its own data. See docs/api-credential-restrictions.md.
/// </summary>
/// <remarks>
/// A restriction is <c>dimension:value</c> or <c>dimension:value1|value2</c>. Restrictions on the same
/// dimension combine by intersection, so adding one can never widen access. An empty intersection
/// permits nothing. Unreadable stored data permits nothing in every dimension. Resolution never throws.
/// </remarks>
public static partial class ApiCredentialRestrictions
{
    /// <summary>
    /// Claim type that carries one restriction on a credential principal. It is deliberately not a
    /// grant claim type, so a restriction can never satisfy a required scope, role or permission.
    /// </summary>
    public const string ClaimType = "api_restriction";

    /// <summary>Most restrictions one credential may carry.</summary>
    public const int MaxRestrictions = 32;

    /// <summary>Longest restriction, in characters.</summary>
    public const int MaxLength = 256;

    /// <summary>Longest dimension or value, in characters.</summary>
    public const int MaxTokenLength = 64;

    /// <summary>
    /// Stored in place of restriction data that cannot be read. It never parses, so a credential
    /// carrying it is restricted to nothing in every dimension.
    /// </summary>
    public const string UnreadableMarker = "!unreadable";

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();

    /// <summary>
    /// Validates one restriction and returns its canonical form: lower case, values de-duplicated
    /// and sorted, for example <c>library-read:private</c>.
    /// </summary>
    public static bool TryNormalize(string? restriction, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(restriction))
        {
            error = "A restriction must not be empty.";
            return false;
        }

        var value = restriction.Trim();
        if (value.Length > MaxLength)
        {
            error = $"A restriction must be {MaxLength} characters or fewer.";
            return false;
        }

        var separator = value.IndexOf(':');
        if (separator <= 0 || separator == value.Length - 1)
        {
            error = $"Restriction '{value}' must be written as dimension:value or dimension:value1|value2.";
            return false;
        }

        var dimension = value[..separator].Trim();
        if (!IsToken(dimension))
        {
            error = $"Restriction dimension '{dimension}' must start with a letter or digit, use only letters, digits, '.', '_' or '-', and be {MaxTokenLength} characters or fewer.";
            return false;
        }

        var values = value[(separator + 1)..].Split('|', StringSplitOptions.TrimEntries);
        if (values.Any(x => !IsToken(x)))
        {
            error = $"Restriction '{value}' has an invalid value. Each value must start with a letter or digit, use only letters, digits, '.', '_' or '-', and be {MaxTokenLength} characters or fewer.";
            return false;
        }

        normalized = $"{dimension.ToLowerInvariant()}:{string.Join('|', values.Select(x => x.ToLowerInvariant()).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))}";
        return true;
    }

    /// <summary>
    /// Validates and canonicalises a credential's restrictions for storage. Returns false with an
    /// error for the first invalid entry, or when there are more than <see cref="MaxRestrictions"/>.
    /// </summary>
    public static bool TryNormalizeAll(IEnumerable<string>? restrictions, out IReadOnlyList<string> normalized, out string? error)
    {
        var result = new List<string>();
        foreach (var restriction in restrictions ?? [])
        {
            if (!TryNormalize(restriction, out var canonical, out error))
            {
                normalized = [];
                return false;
            }

            if (!result.Contains(canonical, StringComparer.Ordinal))
                result.Add(canonical);
        }

        if (result.Count > MaxRestrictions)
        {
            normalized = [];
            error = $"A credential may carry at most {MaxRestrictions} restrictions.";
            return false;
        }

        error = null;
        normalized = result.OrderBy(x => x, StringComparer.Ordinal).ToList();
        return true;
    }

    /// <summary>Resolves stored or claimed restrictions into a ceiling. Never throws.</summary>
    public static ApiCredentialRestrictionSet Resolve(IEnumerable<string?>? restrictions)
    {
        var sources = (restrictions ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()).ToList();
        if (sources.Count == 0)
            return ApiCredentialRestrictionSet.Unrestricted;

        var dimensions = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var canonical = new List<string>();
        var unreadable = false;

        foreach (var source in sources)
        {
            if (!TryNormalize(source, out var normalized, out _))
            {
                unreadable = true;
                continue;
            }

            canonical.Add(normalized);
            var separator = normalized.IndexOf(':');
            var dimension = normalized[..separator];
            var values = normalized[(separator + 1)..].Split('|');

            if (dimensions.TryGetValue(dimension, out var permitted))
                permitted.IntersectWith(values);
            else
                dimensions[dimension] = new HashSet<string>(values, StringComparer.Ordinal);
        }

        return new ApiCredentialRestrictionSet(
            dimensions.ToDictionary(x => x.Key, x => (IReadOnlySet<string>)x.Value, StringComparer.Ordinal),
            canonical.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList(),
            unreadable);
    }

    /// <summary>Resolves the restrictions carried on a request principal. Never throws.</summary>
    public static ApiCredentialRestrictionSet FromPrincipal(ClaimsPrincipal? principal)
        => principal is null
            ? ApiCredentialRestrictionSet.Unrestricted
            : Resolve(principal.FindAll(ClaimType).Select(claim => claim.Value));

    private static bool IsToken(string value)
        => value.Length is > 0 and <= MaxTokenLength && TokenPattern().IsMatch(value);
}

/// <summary>The resolved ceiling for one credential. All comparisons are case-insensitive.</summary>
public sealed class ApiCredentialRestrictionSet
{
    private readonly IReadOnlyDictionary<string, IReadOnlySet<string>> _dimensions;

    internal ApiCredentialRestrictionSet(
        IReadOnlyDictionary<string, IReadOnlySet<string>> dimensions,
        IReadOnlyList<string> restrictions,
        bool hasUnreadableRestrictions)
    {
        _dimensions = dimensions;
        Restrictions = restrictions;
        HasUnreadableRestrictions = hasUnreadableRestrictions;
    }

    /// <summary>A set with no restrictions: every dimension is unrestricted.</summary>
    public static ApiCredentialRestrictionSet Unrestricted { get; } =
        new(new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal), [], false);

    /// <summary>The readable restrictions, in canonical form.</summary>
    public IReadOnlyList<string> Restrictions { get; }

    /// <summary>
    /// True when some restriction could not be read. The set then permits nothing in any dimension,
    /// including dimensions the app does not know about.
    /// </summary>
    public bool HasUnreadableRestrictions { get; }

    /// <summary>True when the credential carries any restriction at all.</summary>
    public bool HasRestrictions => HasUnreadableRestrictions || _dimensions.Count > 0;

    /// <summary>The restricted dimensions, in lower case.</summary>
    public IReadOnlyCollection<string> Dimensions => _dimensions.Keys.ToList();

    /// <summary>Whether <paramref name="dimension"/> has a ceiling. Unrestricted dimensions need no filtering.</summary>
    public bool IsRestricted(string dimension)
        => HasUnreadableRestrictions || _dimensions.ContainsKey(Key(dimension));

    /// <summary>
    /// Whether the restrictions on <paramref name="dimension"/> contradict each other, leaving no
    /// permitted value. Always true when the set is unreadable.
    /// </summary>
    public bool IsContradictory(string dimension)
        => HasUnreadableRestrictions || (_dimensions.TryGetValue(Key(dimension), out var values) && values.Count == 0);

    /// <summary>
    /// The values permitted for <paramref name="dimension"/>, in lower case. Null when the dimension
    /// is unrestricted; empty when nothing is permitted (contradictory or unreadable).
    /// </summary>
    public IReadOnlySet<string>? PermittedValues(string dimension)
    {
        if (HasUnreadableRestrictions)
            return new HashSet<string>();

        return _dimensions.TryGetValue(Key(dimension), out var values) ? values : null;
    }

    /// <summary>
    /// Whether the ceiling allows <paramref name="value"/> in <paramref name="dimension"/>. True for any
    /// value of an unrestricted dimension; false for every value when the dimension is contradictory or
    /// the set is unreadable.
    /// </summary>
    public bool Permits(string dimension, string value)
    {
        var permitted = PermittedValues(dimension);
        return permitted is null || (!string.IsNullOrWhiteSpace(value) && permitted.Contains(value.Trim().ToLowerInvariant()));
    }

    private static string Key(string dimension) => (dimension ?? string.Empty).Trim().ToLowerInvariant();
}
