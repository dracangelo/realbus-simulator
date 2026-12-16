using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

/// <summary>
/// One spelling for every route in the game.
///
/// A route's <b>name</b> is where it runs: its first and last stops,
/// "Kencom - Westlands". It never carries a city code: the city is on screen
/// already, and the old rule stamped "NBO" on every route in every city, so a
/// Berlin service read "NBO S Nordbahnhof - U Bernauer Strasse".
///
/// A route's <b>code</b> is its service number in its city's namespace:
/// "NBO-8" in Nairobi, "BER-12" in Berlin. Routes with no known city stay in
/// Nairobi's namespace, which is also how every save from before this rule keyed
/// them.
///
/// The rules are idempotent: normalising a normalised route changes nothing.
/// </summary>
public static class RouteNaming
{
    /// <summary>Nairobi's code: the namespace for a route whose city is unknown.</summary>
    public const string CityPrefix = "NBO";
    public const string Separator = " - ";
    public const string LoopSuffix = " Loop";
    public const string FallbackName = "City Route";

    static readonly Regex CityCodePrefix = new Regex(@"^[A-Z]{2,3}[A-Z0-9]?-(?=.)", RegexOptions.CultureInvariant);
    static readonly Regex PlaceholderStop = new Regex(
        @"^(?:(?:bus\s*)?stop|platform|halt|stage|node|osm|unnamed(?:\s*stop)?|bus\s*stop)?\s*[#:]?\s*\d*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex LegacyNamePrefix = new Regex(@"^NBO(?:[ _-]+|$)", RegexOptions.CultureInvariant);
    static readonly Regex ReturnSuffix = new Regex(@"\s*\((?:return|inbound|reverse)\)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // ── Codes ───────────────────────────────────────────────────────────────

    /// <summary>
    /// A route number in its city's namespace: "8" in Berlin is "BER-8". Any
    /// earlier city prefix (including the old NBO stamp) is replaced, never stacked.
    /// </summary>
    public static string NormalizeCode(string raw, string fallback = null, string cityCode = null)
    {
        string city = CleanCityCode(cityCode);
        string tail = ServiceNumber(raw, city);
        if (string.IsNullOrEmpty(tail))
            tail = ServiceNumber(fallback, city);
        if (string.IsNullOrEmpty(tail))
            tail = "R";
        return city + "-" + tail;
    }

    /// <summary>
    /// The service number without any city namespace: "NBO-8" and "BER-8" are
    /// both "8". The HUD roundel and the route lower-third print this.
    /// </summary>
    public static string ServiceNumber(string code, string cityCode = null)
    {
        string value = Clean(code).ToUpperInvariant();
        if (value.Length == 0) return string.Empty;
        string city = CleanCityCode(cityCode);

        // Strip the route's own city code, the legacy NBO stamp, and both of them
        // stacked by an older importer run ("NBO-NBO-8", "NBO-BER-8").
        for (int pass = 0; pass < 3; pass++)
        {
            string stripped = StripPrefix(value, city);
            if (stripped == value) stripped = StripPrefix(value, CityPrefix);
            if (stripped == value) break;
            value = stripped;
        }
        return value.Trim('-', '_', ' ', ':', '/');
    }

    /// <summary>True when a code starts with a city namespace ("NBO-", "BER-").</summary>
    public static bool HasCityPrefix(string code)
    {
        return !string.IsNullOrEmpty(code) && CityCodePrefix.IsMatch(code.Trim().ToUpperInvariant());
    }

    /// <summary>
    /// The service number from a code whose city is not known: drops whatever
    /// city namespace leads it ("BER-12" is "12", "NBO-R0" is "R0").
    /// </summary>
    public static string StripAnyCityCode(string code)
    {
        string value = Clean(code).ToUpperInvariant();
        return CityCodePrefix.IsMatch(value) ? ServiceNumber(CityCodePrefix.Replace(value, string.Empty, 1)) : value;
    }

    // ── Names ───────────────────────────────────────────────────────────────

    /// <summary>
    /// "Start - End" from a route's stops, skipping placeholder names such as
    /// "Stop 928938241" from either end. A route that ends where it starts is a
    /// loop: "Strand Station Loop". Null when fewer than one stop has a real name.
    /// </summary>
    public static string NameFromStops(IList<string> stopNames)
    {
        if (stopNames == null || stopNames.Count == 0) return null;
        int first = -1, last = -1;
        for (int i = 0; i < stopNames.Count; i++)
            if (IsMeaningfulStopName(stopNames[i])) { first = i; break; }
        if (first < 0) return null;
        for (int i = stopNames.Count - 1; i >= 0; i--)
            if (IsMeaningfulStopName(stopNames[i])) { last = i; break; }

        string start = TidyStopName(stopNames[first]);
        string end = TidyStopName(stopNames[last]);
        if (last == first || string.Equals(start, end, StringComparison.OrdinalIgnoreCase))
        {
            // Both ends share a name: a loop when the route really goes somewhere in
            // between, otherwise a short hop named after its one real stop.
            return stopNames.Count > 2 ? start + LoopSuffix : start;
        }
        return start + Separator + end;
    }

    /// <summary>
    /// A display name without a city stamp: drops the legacy "NBO " prefix an
    /// older build put on every route. Empty becomes "City Route".
    /// </summary>
    public static string NormalizeName(string raw)
    {
        string name = Clean(raw);
        // Twice: an old importer could stamp the prefix on an already stamped name.
        for (int i = 0; i < 2 && LegacyNamePrefix.IsMatch(name); i++)
            name = LegacyNamePrefix.Replace(name, string.Empty).Trim();
        return name.Length == 0 ? FallbackName : name;
    }

    /// <summary>True for a stop with a name a passenger would recognise.</summary>
    public static bool IsMeaningfulStopName(string stopName)
    {
        string name = Clean(stopName);
        if (name.Length < 2) return false;
        return !PlaceholderStop.IsMatch(name);
    }

    static string TidyStopName(string stopName)
    {
        string name = ReturnSuffix.Replace(Clean(stopName), string.Empty);
        return Regex.Replace(name, @"\s{2,}", " ").Trim();
    }

    // ── Routes ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Names a route by where it runs and puts its code in its city's namespace.
    /// The Grand Tour keeps its authored name; a route without named stops keeps
    /// its own name, cleaned of the legacy city stamp.
    /// </summary>
    public static void Apply(BusRoute route, string cityCode = null)
    {
        if (route == null)
            return;

        string city = !string.IsNullOrWhiteSpace(route.sourceCityCode) ? route.sourceCityCode : cityCode;
        string fallback = route.osmRelationId > 0
            ? "OSM" + route.osmRelationId
            : route.generatedRouteId;
        route.routeNumber = NormalizeCode(route.routeNumber, fallback, city);

        string fromStops = route.isGrandTourRoute ? null : NameFromStops(StopNames(route));
        route.routeName = !string.IsNullOrEmpty(fromStops) ? fromStops : NormalizeName(route.routeName);
    }

    /// <summary>The code the UI prints for a route, in its own city's namespace.</summary>
    public static string DisplayCode(BusRoute route)
    {
        if (route == null)
            return CityPrefix + "-R";
        return NormalizeCode(route.routeNumber,
            route.osmRelationId > 0 ? "OSM" + route.osmRelationId : route.generatedRouteId,
            route.sourceCityCode);
    }

    /// <summary>Stop names in running order, from the scene stops or else the stored stop data.</summary>
    public static List<string> StopNames(BusRoute route)
    {
        var names = new List<string>();
        if (route == null) return names;
        if (route.busStops != null && route.busStops.Length > 0)
        {
            foreach (var stop in route.busStops)
                names.Add(stop != null ? stop.stopName : null);
        }
        else if (route.stops != null)
        {
            foreach (var stop in route.stops)
                names.Add(stop != null ? stop.stopName : null);
        }
        return names;
    }

    static string StripPrefix(string value, string prefix)
    {
        if (string.IsNullOrEmpty(prefix) || !value.StartsWith(prefix, StringComparison.Ordinal)) return value;
        if (value.Length == prefix.Length) return string.Empty;
        char next = value[prefix.Length];
        if (next != '-' && next != '_' && next != ' ' && next != ':' && next != '/') return value;
        return value.Substring(prefix.Length).TrimStart('-', '_', ' ', ':', '/');
    }

    static string CleanCityCode(string cityCode)
    {
        string city = Clean(cityCode).ToUpperInvariant();
        return city.Length == 0 ? CityPrefix : city;
    }

    static string Clean(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
    }
}
