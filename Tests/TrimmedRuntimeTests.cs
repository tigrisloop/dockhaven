using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Markup;

namespace Dockhaven.Tests;

public class TrimmedRuntimeTests
{
    private const string Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    /// <summary>
    /// WPF's XAML reader loads every library that adds types to the standard XAML namespace as soon as it looks a type up by
    /// name ("AncestorType=Window"). A published folder that lacks one of them throws there, and no test host notices, because
    /// it runs on the whole shared framework.
    /// </summary>
    [Fact]
    public void NoLibraryLeftOutOfThePublishedFolderIsOneThatXamlLoadsByItself()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Dockhaven.csproj"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var project = File.ReadAllText(Path.Combine(root!, "Dockhaven.csproj"));
        var pattern = Regex.Match(project, @"IsMatch\('%\(Filename\)%\(Extension\)', '([^']+)'\)").Groups[1].Value;
        Assert.NotEmpty(pattern);

        var leftOut = Directory.EnumerateFiles(Path.GetDirectoryName(typeof(System.Windows.Window).Assembly.Location)!, "*.dll")
            .Where(file => Regex.IsMatch(Path.GetFileName(file), pattern))
            .Select(file => Assembly.Load(Path.GetFileNameWithoutExtension(file)))
            .ToList();

        Assert.DoesNotContain(leftOut, library => library.GetCustomAttributes<XmlnsDefinitionAttribute>()
            .Any(definition => definition.XmlNamespace == Presentation));
    }
}
