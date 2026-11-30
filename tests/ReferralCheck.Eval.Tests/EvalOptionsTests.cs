using ReferralCheck.Eval;
using Xunit;

namespace ReferralCheck.Eval.Tests;

public sealed class EvalOptionsTests
{
    [Fact]
    public void Resolve_AppliesCliOverEnvOverConfigOverDefaults()
    {
        const string configJson = """
            {
              "BaseUrl": "http://config-host:5100/",
              "OutputDir": "config-out"
            }
            """;

        var fromConfig = EvalOptions.Resolve([], _ => null, configJson);
        Assert.Equal("http://config-host:5100", fromConfig.BaseUrl);
        Assert.Equal("config-out", fromConfig.OutputDir);

        var fromEnv = EvalOptions.Resolve(
            [],
            key => key switch
            {
                "REFERRALCHECK_BASE_URL" => "http://env-host:5200/",
                "REFERRALCHECK_OUTPUT_DIR" => "env-out",
                _ => null
            },
            configJson);
        Assert.Equal("http://env-host:5200", fromEnv.BaseUrl);
        Assert.Equal("env-out", fromEnv.OutputDir);

        var fromCli = EvalOptions.Resolve(
            ["--base-url", "http://cli-host:5300/", "--output-dir=cli-out"],
            key => key switch
            {
                "REFERRALCHECK_BASE_URL" => "http://env-host:5200/",
                "REFERRALCHECK_OUTPUT_DIR" => "env-out",
                _ => null
            },
            configJson);
        Assert.Equal("http://cli-host:5300", fromCli.BaseUrl);
        Assert.Equal("cli-out", fromCli.OutputDir);
    }
}
