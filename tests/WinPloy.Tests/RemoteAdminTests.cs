using WinPloy.Core.Deployment;
using WinPloy.Core.Services;

namespace WinPloy.Tests;

public class RemoteAdminHostNameTests
{
    [Theory]
    [InlineData("PC-01")]
    [InlineData("pc.domaine.local")]
    [InlineData("poste_42")]
    [InlineData("10.0.0.5")]
    public void IsValidHostName_AcceptsNamesAndAddresses(string host)
    {
        Assert.True(RemoteAdminService.IsValidHostName(host));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("PC1 & calc")]
    [InlineData("pc;1")]
    [InlineData("pc|1")]
    [InlineData(@"..\..")]
    [InlineData(@"\\serveur\partage")]
    [InlineData("-pc1")]
    [InlineData("pc'1")]
    public void IsValidHostName_RefusesWhatIsNotAHostName(string? host)
    {
        Assert.False(RemoteAdminService.IsValidHostName(host));
    }
}

public class RemoteAdminCommandTests
{
    private static readonly WinRmOptions Http = WinRmOptions.Default;

    [Fact]
    public void Build_Rdp_PassesTheHostToMstsc()
    {
        var command = RemoteAdminService.Build(RemoteAdminAction.Rdp, "PC1", Http, null);

        Assert.Equal("mstsc.exe", command.FileName);
        Assert.Equal("/v:PC1", Assert.Single(command.Arguments));
    }

    [Fact]
    public void Build_AdminShare_OpensTheAdministrativeShare()
    {
        var command = RemoteAdminService.Build(RemoteAdminAction.AdminShare, "PC1", Http, null);

        Assert.Equal("explorer.exe", command.FileName);
        Assert.Equal(@"\\PC1\c$", Assert.Single(command.Arguments));
    }

    [Fact]
    public void Build_Assistance_OffersRemoteAssistance()
    {
        var command = RemoteAdminService.Build(RemoteAdminAction.Assistance, "PC1", Http, null);

        Assert.Equal("msra.exe", command.FileName);
        Assert.Equal(new[] { "/offerra", "PC1" }, command.Arguments);
    }

    [Fact]
    public void Build_PowerShell_FollowsTheWinRmSettings()
    {
        var command = RemoteAdminService.Build(RemoteAdminAction.PowerShell, "PC1", new WinRmOptions(5986, true, true), null);

        Assert.Equal("powershell.exe", command.FileName);
        var script = command.Arguments.Last();
        Assert.Contains("Enter-PSSession -ComputerName 'PC1' -Port 5986", script);
        Assert.Contains("-UseSSL", script);
        Assert.Contains("New-PSSessionOption -SkipCACheck -SkipCNCheck", script);
    }

    [Fact]
    public void Build_PowerShell_WithoutSsl_IgnoresTheCertificateSetting()
    {
        var command = RemoteAdminService.Build(RemoteAdminAction.PowerShell, "PC1", new WinRmOptions(5985, false, true), null);

        var script = command.Arguments.Last();
        Assert.DoesNotContain("-UseSSL", script);
        Assert.DoesNotContain("SkipCACheck", script);
    }

    [Fact]
    public void Build_PowerShell_WithAccount_AsksForThePasswordInTheNativeWindow()
    {
        var command = RemoteAdminService.Build(RemoteAdminAction.PowerShell, "PC1", Http, @"DOMAINE\admin");

        Assert.Contains(@"-Credential (Get-Credential -UserName 'DOMAINE\admin'", command.Arguments.Last());
    }

    [Fact]
    public void Build_PowerShell_WithoutAccount_LetsWinRmChooseTheContext()
    {
        var command = RemoteAdminService.Build(RemoteAdminAction.PowerShell, "PC1", Http, null);

        Assert.DoesNotContain("Get-Credential", command.Arguments.Last());
    }

    /// <summary>Le compte n'est pas contraint comme le nom de poste : son apostrophe doit être doublée.</summary>
    [Fact]
    public void Build_PowerShell_QuotesTheAccountAsAPowerShellLiteral()
    {
        var command = RemoteAdminService.Build(RemoteAdminAction.PowerShell, "PC1", Http, @"DOM\o'brien");

        Assert.Contains(@"-UserName 'DOM\o''brien'", command.Arguments.Last());
    }

    /// <summary>Le message de la fenêtre d'identifiants suit la langue de l'interface.</summary>
    [Fact]
    public void Build_PowerShell_PromptsInTheInterfaceLanguage()
    {
        var command = RemoteAdminService.Build(RemoteAdminAction.PowerShell, "PC1", Http, "admin");
        Assert.Contains("-Message 'Mot de passe de admin", command.Arguments.Last());

        TestCulture.With("en-US", () =>
        {
            var english = RemoteAdminService.Build(RemoteAdminAction.PowerShell, "PC1", Http, "admin");
            Assert.Contains("-Message 'Password for admin", english.Arguments.Last());
        });
    }

    [Theory]
    [InlineData("PC1 & calc")]
    [InlineData("pc;1")]
    [InlineData("")]
    public void Build_InvalidHostName_IsRefusedBeforeAnyCommandIsBuilt(string host)
    {
        Assert.Throws<ArgumentException>(() => RemoteAdminService.Build(RemoteAdminAction.Rdp, host, Http, null));
    }

    [Fact]
    public void Build_EveryAction_ProducesAProgramAndArguments()
    {
        foreach (var action in Enum.GetValues<RemoteAdminAction>())
        {
            var command = RemoteAdminService.Build(action, "PC1", Http, null);

            Assert.EndsWith(".exe", command.FileName);
            Assert.NotEmpty(command.Arguments);
        }
    }
}
