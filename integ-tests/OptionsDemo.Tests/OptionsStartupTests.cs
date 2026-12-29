using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OptionsDemo;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace OptionsDemo.Tests;

/// <summary>
/// <c>AddValidatedOptions&lt;T&gt;()</c> end to end: the generated validator judges the bound
/// configuration, and a bad <c>appsettings.json</c> refuses the host at startup rather than
/// surfacing on first use.
/// </summary>
/// <remarks>
/// The lesson of the ASP.NET Core wave applied to the options wave: the root cause of that gap
/// was that no web app existed in the repository, so this host exists in it.
/// </remarks>
public partial class OptionsStartupTests
{
    private static CancellationToken Ct =>
        TestContext.Current?.CancellationToken ?? CancellationToken.None;

    private static IHost Host(string settingsFile, bool registerValidators = true)
    {
        var builder = new HostApplicationBuilder(
            new HostApplicationBuilderSettings
            {
                // No environment probing, no ambient appsettings - the named file is the whole config.
                DisableDefaults = true,
            }
        );

        builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, settingsFile));

        if (registerValidators)
        {
            builder.Services.AddOptionsDemoValidators();
        }

        builder.Services.AddValidatedOptions<HubOptions>().BindConfiguration("Hub");

        return builder.Build();
    }

    [VerifyTest]
    public async Task BadConfiguration_RefusesTheHost_NamingFieldCodeAndMessage()
    {
        using var host = Host("appsettings.bad.json");

        var error = await ThrowsExactlyAsync<OptionsValidationException>(() => host.StartAsync(Ct));

        error.Message.Should().Contain("hubName [string_length]");
        error.Message.Should().Contain("maxBatchSize [range]");
    }

    [VerifyTest]
    public async Task GoodConfiguration_StartsAndBinds()
    {
        using var host = Host("appsettings.good.json");

        await host.StartAsync(Ct);

        var options = host.Services.GetRequiredService<IOptions<HubOptions>>().Value;

        options.HubName.Should().Be("main-hub");
        options.MaxBatchSize.Should().Be(100);

        await host.StopAsync(Ct);
    }

    [VerifyTest]
    public async Task NoRegisteredValidator_FailsRatherThanValidatingNothing()
    {
        // Asking for validated options and consulting nothing would be a silent no-op - the
        // class of failure this whole release removes.
        using var host = Host("appsettings.good.json", registerValidators: false);

        var error = await ThrowsExactlyAsync<OptionsValidationException>(() => host.StartAsync(Ct));

        error.Message.Should().Contain("No IValidatorFor<HubOptions>");
    }
}
