using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ignis.PluginRegistry;

/// <summary>The rules plugin.json must follow: a copy of what Ignis's PluginManifest refuses, and stricter where that is safe.</summary>
internal static partial class ManifestRules
{
    private const int MaxSettings = 50;

    internal static readonly string[] KnownPermissions = ["clipboard", "paste", "notifications", "launch", "network", "windows"];
    internal static readonly string[] KnownSettingTypes = ["string", "secret", "bool", "number", "choice", "path", "button"];

    // The same patterns as Ignis's PluginManifest and PluginSetting.
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\\z")] private static partial Regex IdPattern();
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_.-]{0,63}\\z")] private static partial Regex SettingKeyPattern();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <param name="json">The bytes of plugin.json.</param>
    /// <param name="folder">The top folder plugin.json is in, with a trailing '/', or "" at the root.</param>
    /// <param name="names">The normalised names of every entry of the package.</param>
    public static PackageResult Check(byte[] json, string folder, IReadOnlyList<string> names)
    {
        var problems = new List<string>();
        Dto? dto;
        try
        {
            // The stream overload Ignis uses skips a UTF-8 byte order mark; the byte overload does not.
            if (json is [0xEF, 0xBB, 0xBF, ..])
                json = json[3..];
            dto = JsonSerializer.Deserialize<Dto>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            problems.Add($"plugin.json could not be read: {ex.Message}");
            return new PackageResult(null, null, null, problems);
        }

        if (dto is null)
        {
            problems.Add("plugin.json is empty.");
            return new PackageResult(null, null, null, problems);
        }

        CheckManifest(dto, folder, names, problems);

        var settingTypes = (dto.Settings ?? []).Where(s => s?.Type is not null).Select(s => s!.Type!).Distinct().ToList();
        var snapshot = new ManifestSnapshot(
            dto.Name ?? "", dto.Description, dto.Author, dto.Keyword, dto.ProtocolVersion ?? 0, dto.MinIgnisVersion,
            dto.Permissions ?? [], dto.Global, dto.Fallback, dto.Items is not null, settingTypes);
        return new PackageResult(dto.Id, dto.Version, snapshot, problems);
    }

    private static void CheckManifest(Dto dto, string folder, IReadOnlyList<string> names, List<string> problems)
    {
        if (string.IsNullOrEmpty(dto.Id) || !IdPattern().IsMatch(dto.Id))
            problems.Add($"plugin.json: id \"{dto.Id}\" is not allowed; use letters, digits, '.', '_' and '-', start with a letter or digit, at most 128 characters.");

        if (string.IsNullOrWhiteSpace(dto.Name))
            problems.Add("plugin.json: name is required.");

        if (dto.Startup is not null
            && !string.Equals(dto.Startup, "onDemand", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(dto.Startup, "eager", StringComparison.OrdinalIgnoreCase))
            problems.Add($"plugin.json: startup \"{dto.Startup}\" must be \"onDemand\" or \"eager\".");

        if (dto.ProtocolVersion != 1)
            problems.Add($"plugin.json: protocolVersion must be 1, not {(dto.ProtocolVersion?.ToString() ?? "missing")}.");

        if (dto.MinIgnisVersion is not null && !Version.TryParse(dto.MinIgnisVersion, out _))
            problems.Add($"plugin.json: minIgnisVersion \"{dto.MinIgnisVersion}\" is not a version number.");

        foreach (var p in dto.Permissions ?? [])
            if (!KnownPermissions.Contains(p, StringComparer.Ordinal))
                problems.Add($"plugin.json: permission \"{p}\" is not one the registry accepts ({string.Join(", ", KnownPermissions)}).");

        CheckRun(dto.Run, folder, names, problems);
        CheckItems(dto, problems);
        CheckSettings(dto.Settings, problems);
    }

    private static void CheckRun(RunDto? run, string folder, IReadOnlyList<string> names, List<string> problems)
    {
        if (run is null || string.IsNullOrWhiteSpace(run.Command))
        {
            problems.Add("plugin.json: run.command is required; say which program to start.");
            return;
        }

        var command = run.Command;
        var path = command.Replace('\\', '/');
        var segments = path.Split('/');

        // Relative and inside the package: no drive, no leading slash, never above the package's folder.
        var depth = 0;
        var inside = !path.StartsWith('/') && !path.Contains(':');
        foreach (var segment in segments)
        {
            if (segment is "" or ".") continue;
            if (segment == "..") depth--; else depth++;
            if (depth < 0) inside = false;
        }

        if (!inside || depth == 0)
        {
            problems.Add($"plugin.json: run.command \"{command}\" must be a path inside the package.");
            return;
        }

        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            problems.Add($"plugin.json: run.command \"{command}\" must name an .exe file.");
            return;
        }

        var kept = new List<string>();
        foreach (var segment in segments)
        {
            if (segment is "" or ".") continue;
            if (segment == "..") kept.RemoveAt(kept.Count - 1); else kept.Add(segment);
        }

        var wanted = folder + string.Join('/', kept);
        if (!names.Any(n => string.Equals(n, wanted, StringComparison.OrdinalIgnoreCase)))
            problems.Add($"plugin.json: run.command \"{command}\" is not a file in the package.");
    }

    private static void CheckItems(Dto dto, List<string> problems)
    {
        if (dto.Items is not { } items)
            return;

        if (items.Refresh is not null)
        {
            try
            {
                if (System.Xml.XmlConvert.ToTimeSpan(items.Refresh) < TimeSpan.FromMinutes(1))
                    problems.Add($"plugin.json: items.refresh \"{items.Refresh}\" is under one minute; ask for \"PT1M\" or longer.");
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                problems.Add($"plugin.json: items.refresh \"{items.Refresh}\" is not an ISO 8601 duration such as \"PT1H\".");
            }
        }

        if (string.IsNullOrEmpty(dto.Keyword) && !dto.Global && !items.Global)
            problems.Add("plugin.json: items need a keyword or global: true, or they could never be searched.");
    }

    private static void CheckSettings(List<SettingDto?>? settings, List<string> problems)
    {
        if (settings is null)
            return;

        if (settings.Count > MaxSettings)
            problems.Add($"plugin.json: more than {MaxSettings} settings.");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in settings)
        {
            if (s is null)
            {
                problems.Add("plugin.json: settings has an empty entry.");
                continue;
            }

            if (s.Key is null || !SettingKeyPattern().IsMatch(s.Key))
                problems.Add($"plugin.json: setting key \"{s.Key}\" is not allowed; start with a letter, then use letters, digits, '.', '_' and '-' (at most 64).");
            else if (!seen.Add(s.Key))
                problems.Add($"plugin.json: two settings have the key \"{s.Key}\" (keys are not case sensitive).");

            if (string.IsNullOrWhiteSpace(s.Type))
                problems.Add($"plugin.json: setting \"{s.Key}\" has no type.");
            else if (!KnownSettingTypes.Contains(s.Type, StringComparer.Ordinal))
                problems.Add($"plugin.json: setting \"{s.Key}\" has the type \"{s.Type}\", which is not one of {string.Join(", ", KnownSettingTypes)}.");

            if (string.IsNullOrWhiteSpace(s.Label))
                problems.Add($"plugin.json: setting \"{s.Key}\" has no label.");

            CheckSettingValues(s, problems);
        }
    }

    private static void CheckSettingValues(SettingDto s, List<string> problems)
    {
        var type = s.Type ?? "";
        if (!KnownSettingTypes.Contains(type, StringComparer.Ordinal))
            return; // already refused

        string At(string what) => $"plugin.json: setting \"{s.Key}\" {what}.";
        JsonElement? def = s.Default is { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } ? null : s.Default;

        if (def is { } value)
        {
            if (type is "secret" or "button")
                problems.Add(At($"is a {type} and cannot have a default"));
            else
            {
                var fits = type switch
                {
                    "string" or "path" or "choice" => value.ValueKind == JsonValueKind.String,
                    "number" => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var d) && double.IsFinite(d),
                    _ => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                };
                if (!fits)
                {
                    problems.Add(At($"has a default of the wrong kind for a {type}"));
                    def = null;
                }
            }
        }

        if (type == "choice")
        {
            if (s.Choices is not { Count: > 0 })
                problems.Add(At("is a choice and needs a non-empty \"choices\" list"));
            else if (def is { ValueKind: JsonValueKind.String } chosen && !s.Choices.Contains(chosen.GetString()!, StringComparer.Ordinal))
                problems.Add(At("has a default that is not one of its choices"));
        }

        if (type == "number")
        {
            if (s.Min > s.Max)
                problems.Add(At("has a min above its max"));
            if (def is { ValueKind: JsonValueKind.Number } number)
            {
                var n = number.GetDouble();
                if (n < s.Min || n > s.Max)
                    problems.Add(At("has a default outside its min and max"));
            }
        }

        if (s.PathKind is not null && s.PathKind is not ("file" or "folder"))
            problems.Add(At($"has a pathKind of \"{s.PathKind}\"; use \"file\" or \"folder\""));
    }

    private sealed class Dto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public string? Version { get; set; }
        public string? Author { get; set; }
        public string? Icon { get; set; }
        public string? LogLevel { get; set; }
        public int? ProtocolVersion { get; set; }
        public string? MinIgnisVersion { get; set; }
        public RunDto? Run { get; set; }
        public string? Keyword { get; set; }
        public bool Global { get; set; }
        public bool Fallback { get; set; }
        public string? Startup { get; set; }
        public List<string>? Permissions { get; set; }
        public ItemsDto? Items { get; set; }
        public List<SettingDto?>? Settings { get; set; }
    }

    private sealed class SettingDto
    {
        public string? Key { get; set; }
        public string? Type { get; set; }
        public string? Label { get; set; }
        public string? Description { get; set; }
        public JsonElement? Default { get; set; }
        public List<string>? Choices { get; set; }
        public double? Min { get; set; }
        public double? Max { get; set; }
        public string? PathKind { get; set; }
    }

    private sealed class ItemsDto
    {
        public string? Refresh { get; set; }
        public bool Watch { get; set; }
        public bool Global { get; set; }
    }

    private sealed class RunDto
    {
        public string? Command { get; set; }
        public List<string>? Args { get; set; }
    }
}
