using System.Diagnostics;
using System.IO;
using System.IO.Compression;

namespace Dockhaven.Tests;

/// <summary>
/// The release scripts, run for real with stand-ins: the signing command only writes down what it was given,
/// and vpk is a function that writes down its arguments.
/// </summary>
public sealed class ReleaseSigningTests : IDisposable
{
    /// <summary>A file Microsoft signed, and one nobody signed: both are on every PC that runs these tests.</summary>
    private static readonly string Signed = typeof(object).Assembly.Location;
    private static readonly string Unsigned = typeof(ReleaseSigningTests).Assembly.Location;

    private readonly string _folder = Directory.CreateTempSubdirectory("dh signing ").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void TheCommandGetsEveryUnsignedFileInQuotesAndNoSignedOne()
    {
        var app = Put("Dockhaven.exe", Unsigned);
        var recovery = Put("Dockhaven Recovery.exe", Unsigned);
        var runtime = Put("runtime.dll", Signed);

        var (code, output) = SignFiles([app, recovery, runtime], StandIn(), required: false);

        Assert.True(code == 0, output);
        Assert.Equal([$"\"{app}\"", $"\"{recovery}\""], Calls());
    }

    [Fact]
    public void AFailingCommandStopsTheRunAndIsNotPrinted()
    {
        var command = Script("fail.cmd", "@exit /b 3");

        var (code, output) = SignFiles([Put("Dockhaven.exe", Unsigned)], $"\"{command}\" /password do-not-print {{{{file}}}}", required: false);

        Assert.NotEqual(0, code);
        Assert.Contains("Dockhaven.exe", output);
        Assert.DoesNotContain("do-not-print", output);
    }

    [Fact]
    public void ACommandThatNamesNoFileIsRefused()
    {
        var (code, output) = SignFiles([Put("Dockhaven.exe", Unsigned)], "echo signed", required: false);

        Assert.NotEqual(0, code);
        Assert.Contains("{{file}}", output);
    }

    [Fact]
    public void RequiredRefusesAFileTheCommandLeftUnsigned()
    {
        var (code, output) = SignFiles([Put("Dockhaven.exe", Unsigned)], StandIn() + " /password do-not-print", required: true);

        Assert.NotEqual(0, code);
        Assert.Contains("Dockhaven.exe", output);
        Assert.DoesNotContain("do-not-print", output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithoutACommandTheFilesStayUnsignedUnlessASignatureIsRequired(bool required)
    {
        var (code, output) = SignFiles([Put("Dockhaven.exe", Unsigned)], "", required);

        Assert.True(required == (code != 0), output);
        Assert.Contains(required ? "no signing command" : "unsigned", output);
    }

    [Fact]
    public void WithoutACommandVpkPacksUnsignedAndSaysSo()
    {
        var (code, output) = Pack(command: null, required: false);

        Assert.True(code == 0, output);
        Assert.Contains("unsigned", output);
        Assert.DoesNotContain("--signTemplate", VpkArguments());
    }

    [Fact]
    public void TheCommandGoesToVpkAndUpstreamLibrariesAreNotSigned()
    {
        var command = StandIn();

        var (code, output) = Pack(command, required: false);

        Assert.True(code == 0, output);
        var arguments = VpkArguments();
        Assert.Equal(command, arguments[Array.IndexOf(arguments, "--signTemplate") + 1]);
        var exclude = new System.Text.RegularExpressions.Regex(arguments[Array.IndexOf(arguments, "--signExclude") + 1]);
        Assert.Matches(exclude, @"C:\temp\velopack\QRCoder.dll");
        Assert.Matches(exclude, @"C:\temp\velopack\Velopack.dll");
        Assert.DoesNotMatch(exclude, @"C:\temp\velopack\Dockhaven.dll");
        Assert.DoesNotMatch(exclude, @"C:\temp\velopack\tigrisloop.Dockhaven-win-Setup.exe");
    }

    [Fact]
    public void ThePackageIsNotBuiltWithACommandThatNamesNoFile()
    {
        var (code, output) = Pack("echo signed", required: false);

        Assert.NotEqual(0, code);
        Assert.Contains("{{file}}", output);
        Assert.False(File.Exists(Path.Combine(_folder, "vpk.txt")));
    }

    [Fact]
    public void RequiredWithoutACommandStopsBeforeVpk()
    {
        var (code, output) = Pack(command: null, required: true);

        Assert.NotEqual(0, code);
        Assert.Contains("signing command", output);
        Assert.False(File.Exists(Path.Combine(_folder, "vpk.txt")));
    }

    [Fact]
    public void RequiredAcceptsSignedFilesAndUnsignedUpstreamLibraries()
    {
        var (code, output) = Pack(StandIn(), required: true,
            packaged: [("Dockhaven.exe", Signed), ("Squirrel.exe", Signed), ("QRCoder.dll", Unsigned), ("Velopack.dll", Unsigned)]);

        Assert.True(code == 0, output);
    }

    [Theory]
    [InlineData("Dockhaven.dll")]
    [InlineData("Squirrel.exe")]
    public void RequiredRefusesAnUnsignedFileInThePackage(string name)
    {
        var (code, output) = Pack(StandIn(), required: true, packaged: [("Dockhaven.exe", Signed), (name, Unsigned)]);

        Assert.NotEqual(0, code);
        Assert.Contains(name, output);
    }

    [Fact]
    public void RequiredRefusesAnUnsignedSetup()
    {
        var (code, output) = Pack(StandIn(), required: true, setup: Unsigned);

        Assert.NotEqual(0, code);
        Assert.Contains("Setup.exe", output);
    }

    /// <summary>The workflow runs only at a release, so this holds its order: what goes into a setup is signed before it is packed.</summary>
    [Fact]
    public void TheWorkflowSignsEveryStepAndKeepsTheSecretsInTheEnvironment()
    {
        var workflow = File.ReadAllText(Path.Combine(Root(), ".github", "workflows", "release.yml"));

        var order = new[]
        {
            "-ReleaseDirectory $velopack @sign",
            "./tools/sign-files.ps1 -Path (Join-Path $bridge 'Dockhaven.exe'), (Join-Path $bridge 'Dockhaven Recovery.exe'), (Join-Path $bridge 'dockhaven-shell.exe') @sign",
            "& $compiler ",
            "./tools/sign-files.ps1 -Path (Join-Path $inno \"Dockhaven-Setup-$version.exe\") @sign",
        }.Select(line => workflow.IndexOf(line, StringComparison.Ordinal)).ToArray();

        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);
        Assert.Contains("SIGN_COMMAND: ${{ secrets.SIGN_COMMAND }}", workflow);
        Assert.Contains("SIGNPATH_API_TOKEN: ${{ secrets.SIGNPATH_API_TOKEN }}", workflow);
    }

    /// <summary>The build step also runs NuGet, the app and a downloaded Inno Setup: none of them may find a signing secret in its environment.</summary>
    [Fact]
    public void OnlyTheSigningCallsSeeTheSecrets()
    {
        var workflow = File.ReadAllText(Path.Combine(Root(), ".github", "workflows", "release.yml"));
        var lines = workflow.Split('\n').Select(line => line.Trim()).ToArray();

        var removed = Array.IndexOf(lines, "Remove-Item Env:SIGN_COMMAND, Env:SIGNPATH_API_TOKEN -ErrorAction Ignore");
        Assert.InRange(removed, 0, Array.IndexOf(lines, "dotnet tool restore") - 1);
        var signing = lines.Where(line => line.Contains("@sign")).ToArray();
        Assert.Equal(3, signing.Length);
        Assert.All(signing, line => Assert.StartsWith("Invoke-WithToken { ./tools/", line));
    }

    /// <summary>Without the icon helper every icon would be the generic one: no setup goes out without it.</summary>
    [Fact]
    public void TheIconHelperIsInTheSetups()
    {
        Assert.Contains("Source: \"{#SourceDir}\\dockhaven-shell.exe\"", File.ReadAllText(Path.Combine(Root(), "installer", "Dockhaven.iss")));
        Assert.Contains("'dockhaven-shell.exe'", File.ReadAllText(Tool("pack-velopack.ps1")));
        Assert.Contains("dockhaven-shell.exe\" Link=\"dockhaven-shell.exe\"", File.ReadAllText(Path.Combine(Root(), "Dockhaven.csproj")).Replace("native/out/", ""));
        Assert.Contains("ExcludeFromSingleFile=\"true\"", File.ReadAllText(Path.Combine(Root(), "Dockhaven.csproj")));
    }

    /// <summary>SignPath refuses to sign a file that does not name its product and version.</summary>
    [Fact]
    public void TheRecoveryToolCarriesTheAppsNameAndVersion()
    {
        var project = Path.Combine(Root(), "Dockhaven.csproj");
        var version = System.Xml.Linq.XDocument.Load(project).Descendants("Version").Single().Value;

        var (code, output) = PowerShell($"dotnet msbuild {Quote(project)} -nologo -t:PublishRecovery -p:Configuration=Release "
            + $"{Quote("-p:PublishDir=" + _folder + Path.DirectorySeparatorChar)}; exit $LASTEXITCODE");

        Assert.True(code == 0, output);
        var built = FileVersionInfo.GetVersionInfo(Path.Combine(_folder, "Dockhaven Recovery.exe"));
        Assert.Equal(("Dockhaven", version), (built.ProductName, built.ProductVersion));
    }

    private string Put(string name, string source)
    {
        var path = Path.Combine(_folder, name);
        File.Copy(source, path);
        return path;
    }

    private string Script(string name, string line)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, line + Environment.NewLine);
        return path;
    }

    private string StandIn() => $"\"{Script("sign.cmd", "@echo %*>>\"%~dp0signed.txt\"")}\" {{{{file}}}}";

    private string[] Calls() => File.ReadAllLines(Path.Combine(_folder, "signed.txt"));

    private string[] VpkArguments() => File.ReadAllLines(Path.Combine(_folder, "vpk.txt"));

    private static (int Code, string Output) SignFiles(string[] files, string command, bool required) =>
        PowerShell($"& {Quote(Tool("sign-files.ps1"))} -Path {string.Join(',', files.Select(Quote))} -SignTemplate {Quote(command)}"
            + (required ? " -RequireSignature" : ""));

    private (int Code, string Output) Pack(string? command, bool required,
        (string Name, string Source)[]? packaged = null, string? setup = null)
    {
        var publish = Directory.CreateDirectory(Path.Combine(_folder, "publish")).FullName;
        var release = Directory.CreateDirectory(Path.Combine(_folder, "release")).FullName;
        File.WriteAllText(Path.Combine(publish, "Dockhaven.exe"), "");
        File.WriteAllText(Path.Combine(publish, "Dockhaven Recovery.exe"), "");
        File.WriteAllText(Path.Combine(publish, "dockhaven-shell.exe"), "");
        // What the real vpk would leave behind.
        File.Copy(setup ?? Signed, Path.Combine(release, "tigrisloop.Dockhaven-win-Setup.exe"));
        File.WriteAllText(Path.Combine(release, "releases.win.json"), "{}");
        using (var zip = ZipFile.Open(Path.Combine(release, "tigrisloop.Dockhaven-1.0.0-full.nupkg"), ZipArchiveMode.Create))
            foreach (var (name, source) in packaged ?? [("Dockhaven.exe", Signed)])
                zip.CreateEntryFromFile(source, "lib/app/" + name);

        var vpk = "function dotnet { $args | Set-Content -LiteralPath " + Quote(Path.Combine(_folder, "vpk.txt")) + "; $global:LASTEXITCODE = 0 }";
        return PowerShell($"{vpk}; & {Quote(Tool("pack-velopack.ps1"))} -Version 1.0.0 -PublishDirectory {Quote(publish)} -ReleaseDirectory {Quote(release)}"
            + (command is null ? "" : $" -SignTemplate {Quote(command)}") + (required ? " -RequireSignature" : ""));
    }

    private static string Tool(string name) => Path.Combine(Root(), "tools", name);

    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        return root!;
    }

    private static string Quote(string text) => "'" + text.Replace("'", "''") + "'";

    private static (int Code, string Output) PowerShell(string command)
    {
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // The catch prints the message on one line: the normal error view wraps it at the console width.
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-Command", $"try {{ {command} }} catch {{ Write-Output $_.Exception.Message; exit 1 }}" })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(true);
            throw new TimeoutException("The script did not finish.");
        }
        return (process.ExitCode, output.Result + error.Result);
    }
}
