using System.Text.Json;

namespace ReferralCheck.Eval;

/// <summary>
/// Configuration for <c>ReferralCheck.Eval</c> resolved from CLI arguments, environment variables, and JSON config.
/// </summary>
public sealed record EvalOptions(string BaseUrl, string OutputDir)
{
    public const string DefaultBaseUrl = "http://localhost:5102";
    public const string DefaultOutputDir = "docs/eval-results";

    /// <summary>
    /// Resolves options with precedence: CLI args &gt; environment variables &gt; JSON config &gt; built-in defaults.
    /// </summary>
    public static EvalOptions Resolve(
        string[] args,
        Func<string, string?> getEnvironmentVariable,
        string? configJsonContent = null)
    {
        var (configBaseUrl, configOutputDir) = ParseConfig(configJsonContent);
        var (cliBaseUrl, cliOutputDir) = ParseArgs(args);

        var envBaseUrl = getEnvironmentVariable("REFERRALCHECK_BASE_URL");
        var envOutputDir = getEnvironmentVariable("REFERRALCHECK_OUTPUT_DIR");

        var rawBaseUrl = FirstNonWhiteSpace(cliBaseUrl, envBaseUrl, configBaseUrl, DefaultBaseUrl);
        var outputDir = FirstNonWhiteSpace(cliOutputDir, envOutputDir, configOutputDir, DefaultOutputDir);

        return new EvalOptions(rawBaseUrl.TrimEnd('/'), outputDir);
    }

    private static (string? BaseUrl, string? OutputDir) ParseConfig(string? configJsonContent)
    {
        if (string.IsNullOrWhiteSpace(configJsonContent))
        {
            return (null, null);
        }

        using var doc = JsonDocument.Parse(configJsonContent);
        var root = doc.RootElement;
        var baseUrl = TryGetString(root, "BaseUrl");
        var outputDir = TryGetString(root, "OutputDir");
        return (baseUrl, outputDir);
    }

    private static string? TryGetString(JsonElement root, string propertyName)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.String)
            {
                return prop.Value.GetString();
            }
        }

        return null;
    }

    private static (string? BaseUrl, string? OutputDir) ParseArgs(string[] args)
    {
        string? baseUrl = null;
        string? outputDir = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (TryReadArgValue(args, ref i, arg, "--base-url", out var parsedUrl))
            {
                baseUrl = parsedUrl;
            }
            else if (TryReadArgValue(args, ref i, arg, "--output-dir", out var parsedDir))
            {
                outputDir = parsedDir;
            }
        }

        return (baseUrl, outputDir);
    }

    private static bool TryReadArgValue(
        string[] args,
        ref int index,
        string current,
        string flag,
        out string? value)
    {
        if (string.Equals(current, flag, StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
        {
            value = args[++index];
            return true;
        }

        var prefix = $"{flag}=";
        if (current.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = current[prefix.Length..];
            return true;
        }

        value = null;
        return false;
    }

    private static string FirstNonWhiteSpace(params string?[] candidates) =>
        candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim() ?? string.Empty;
}
