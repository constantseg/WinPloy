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

public class RemoteAdminRunDialogTests
{
    private static readonly WinRmOptions Http = WinRmOptions.Default;

    [Theory]
    [InlineData(RemoteAdminAction.Rdp, "mstsc.exe /v:PC1")]
    [InlineData(RemoteAdminAction.AdminShare, @"\\PC1\c$")]
    [InlineData(RemoteAdminAction.Assistance, "msra.exe /offerra PC1")]
    public void ToRunDialogText_IsWhatOneTypesInWinR(RemoteAdminAction action, string expected)
    {
        Assert.Equal(expected, RemoteAdminService.Build(action, "PC1", Http, null).ToRunDialogText());
    }

    /// <summary>Seul l'Explorateur se contente du chemin : les autres gardent leur programme.</summary>
    [Fact]
    public void ToCommandLine_AdminShare_KeepsTheProgram()
    {
        var command = RemoteAdminService.Build(RemoteAdminAction.AdminShare, "PC1", Http, null);

        Assert.Equal(@"explorer.exe \\PC1\c$", command.ToCommandLine());
    }

    [Theory]
    [InlineData(RemoteAdminAction.Rdp, true)]
    [InlineData(RemoteAdminAction.AdminShare, true)]
    [InlineData(RemoteAdminAction.Assistance, true)]
    [InlineData(RemoteAdminAction.PowerShell, false)]
    public void SupportsRunDialog_ExcludesOnlyThePowerShellSession(RemoteAdminAction action, bool expected)
    {
        Assert.Equal(expected, RemoteAdminService.SupportsRunDialog(action));
    }

    [Theory]
    [InlineData("PC1", "PC1")]
    [InlineData("", "\"\"")]
    [InlineData("a b", "\"a b\"")]
    [InlineData("a\tb", "\"a\tb\"")]
    [InlineData("dit \"oui\"", "\"dit \\\"oui\\\"\"")]
    [InlineData(@"C:\Program Files\", @"""C:\Program Files\\""")]
    [InlineData(@"\\PC1\c$", @"\\PC1\c$")]
    [InlineData(@"a\""b", @"""a\\\""b""")]
    [InlineData(@"C:\dossier\\", @"C:\dossier\\")]
    public void QuoteArgument_FollowsTheWindowsCommandLineRules(string argument, string expected)
    {
        Assert.Equal(expected, RemoteAdminService.QuoteArgument(argument));
    }

    [Fact]
    public void FindProgram_ReturnsTheFirstDirectoryHoldingTheProgram()
    {
        using var first = new TempDirectory();
        using var second = new TempDirectory();
        using var third = new TempDirectory();
        File.WriteAllText(second.File("msra.exe"), "");
        File.WriteAllText(third.File("msra.exe"), "");

        Assert.Equal(second.File("msra.exe"), RemoteAdminService.FindProgram("msra.exe", [first.Path, second.Path, third.Path]));
    }

    /// <summary>Le cas de msra.exe sur un Windows Server sans la fonctionnalité Assistance à distance.</summary>
    [Fact]
    public void FindProgram_AbsentEverywhere_ReturnsNull()
    {
        using var directory = new TempDirectory();

        Assert.Null(RemoteAdminService.FindProgram("msra.exe", [directory.Path]));
    }

    /// <summary>Le PATH contient souvent des entrées vides ou entre guillemets.</summary>
    [Fact]
    public void FindProgram_IgnoresEmptyAndQuotedPathEntries()
    {
        using var directory = new TempDirectory();
        File.WriteAllText(directory.File("mstsc.exe"), "");

        Assert.Equal(
            directory.File("mstsc.exe"),
            RemoteAdminService.FindProgram("mstsc.exe", ["", "   ", "\"" + directory.Path + "\""]));
    }

    [Fact]
    public void FindProgram_FullPath_IsOnlyChecked()
    {
        using var directory = new TempDirectory();
        var program = directory.File("outil.exe");

        Assert.Null(RemoteAdminService.FindProgram(program, [directory.Path]));
        File.WriteAllText(program, "");
        Assert.Equal(program, RemoteAdminService.FindProgram(program, []));
    }

    /// <summary>Un dossier homonyme n'est pas un programme.</summary>
    [Fact]
    public void FindProgram_SkipsADirectoryWithTheProgramName()
    {
        using var first = new TempDirectory();
        using var second = new TempDirectory();
        Directory.CreateDirectory(first.File("msra.exe"));
        File.WriteAllText(second.File("msra.exe"), "");

        Assert.Equal(second.File("msra.exe"), RemoteAdminService.FindProgram("msra.exe", [first.Path, second.Path]));
    }
}
