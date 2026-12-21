using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Core;

/// <summary>
/// File Explorer never modifies the user's files. These tests pin that down at the API surface
/// (.NET) and in the browser modules that hold the real file handles (JavaScript).
/// </summary>
public class ReadOnlyGuaranteeTests
{
    // ---- .NET API surface -----------------------------------------------------------------

    private static readonly Regex MutatingVerb = new(
        @"^(Write|Delete|Remove|Rename|Move|Create|Copy|Save|Truncate|Append|Overwrite|Put|Set|Add|Mkdir|Unlink|Replace|Modify|Update|Erase|Empty|Clear|Deny)",
        RegexOptions.CultureInvariant);

    private static IEnumerable<MethodInfo> PublicMethods(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName);

    [Fact]
    public void IReadOnlyFileSystem_exposes_exactly_the_known_read_members()
    {
        var type = typeof(IReadOnlyFileSystem);
        Assert.Empty(type.GetProperties());
        Assert.Empty(type.GetEvents());
        Assert.Empty(type.GetInterfaces());
        Assert.Equal(
        [
            "CreateObjectUrlAsync", "DownloadAsync", "ListAsync", "LoadMetadataAsync", "ReadTextAsync", "ReadTextBatchAsync",
            "ReleaseObjectUrlsAsync", "StatAsync", "WalkAsync",
        ], type.GetMethods().Select(m => m.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void IReadOnlyFileSystem_has_no_mutating_verbs_except_blob_urls()
    {
        // CreateObjectUrlAsync makes a blob: URL for previews in browser memory; it creates nothing on disk.
        var offenders = typeof(IReadOnlyFileSystem).GetMethods().Select(m => m.Name)
            .Where(n => MutatingVerb.IsMatch(n) && n != "CreateObjectUrlAsync");
        Assert.Empty(offenders);
    }

    [Fact]
    public void IReadOnlyFileSystem_methods_never_accept_content_to_write()
    {
        var suspicious = typeof(IReadOnlyFileSystem).GetMethods().SelectMany(m => m.GetParameters())
            .Where(p => p.ParameterType == typeof(byte[]) || p.ParameterType == typeof(Stream)
                        || (p.ParameterType == typeof(string) && p.Name is "content" or "text" or "data" or "newName" or "destination" or "target"));
        Assert.Empty(suspicious);
    }

    /// <summary>Public members of the implementations that are not reads, each with the reason it is safe.</summary>
    private static readonly Dictionary<Type, string[]> AllowedNonReadMembers = new()
    {
        [typeof(BrowserFileSystemService)] =
        [
            "CreateObjectUrlAsync",  // blob: URL in browser memory for previews
            "RemoveMountAsync",      // forgets the stored handle; the folder itself is untouched
            "SetLabelAsync",         // display label stored in IndexedDB
        ],
        [typeof(InMemoryFileSystem)] =
        [
            // Test-fixture builders; they are not part of IReadOnlyFileSystem, so no service can call them.
            "AddRoot", "AddDirectory", "AddFile", "AddBinary", "Deny", "Remove", "RemoveRoot", "CreateObjectUrlAsync",
        ],
    };

    [Fact]
    public void File_system_implementations_add_no_write_members()
    {
        var implementations = typeof(IReadOnlyFileSystem).Assembly.GetTypes()
            .Where(t => typeof(IReadOnlyFileSystem).IsAssignableFrom(t) && !t.IsInterface).ToList();
        Assert.Equal([typeof(BrowserFileSystemService), typeof(InMemoryFileSystem)], implementations.OrderBy(t => t.Name));
        foreach (var type in implementations)
        {
            var offenders = PublicMethods(type).Select(m => m.Name).Distinct()
                .Where(n => MutatingVerb.IsMatch(n) && !AllowedNonReadMembers[type].Contains(n)).ToList();
            Assert.True(offenders.Count == 0, $"{type.Name} exposes {string.Join(", ", offenders)}");
        }
    }

    [Fact]
    public void Nothing_in_the_app_implements_a_writable_file_system()
    {
        var types = typeof(IReadOnlyFileSystem).Assembly.GetTypes();
        Assert.DoesNotContain(types, t => t.Name.Contains("Writable", StringComparison.OrdinalIgnoreCase)
                                          || t.Name.Contains("WriteableFileSystem", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Services that read files get them only through <see cref="IReadOnlyFileSystem"/>.</summary>
    [Fact]
    public void Services_that_take_the_file_system_have_no_file_mutating_members()
    {
        var fileVerb = new Regex(@"^(Write|Delete|Rename|Move|Copy|Save|Truncate|Append|Overwrite|Create)(File|Folder|Directory|Entry|Entries|Item|Items|Text|Bytes|Async$)");
        var services = typeof(IReadOnlyFileSystem).Assembly.GetTypes()
            .Where(t => t.GetConstructors().Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(IReadOnlyFileSystem))))
            .ToList();
        Assert.Contains(typeof(NavigationService), services);
        Assert.Contains(typeof(PreviewService), services);
        Assert.Contains(typeof(FileIndexService), services);
        Assert.Contains(typeof(FileSearchService), services);
        foreach (var service in services)
        {
            var offenders = PublicMethods(service).Select(m => m.Name).Where(n => fileVerb.IsMatch(n)).ToList();
            Assert.True(offenders.Count == 0, $"{service.Name} exposes {string.Join(", ", offenders)}");

            // The only file-system dependency is the read-only abstraction (never the concrete browser service).
            var fsParameters = service.GetConstructors().SelectMany(c => c.GetParameters())
                .Where(p => p.ParameterType.Namespace == "System.IO" || p.ParameterType == typeof(BrowserFileSystemService));
            Assert.Empty(fsParameters);
        }
    }

    [Fact]
    public void Navigation_exposes_the_file_system_only_as_read_only()
    {
        var property = typeof(NavigationService).GetProperty(nameof(NavigationService.FileSystem))!;
        Assert.Equal(typeof(IReadOnlyFileSystem), property.PropertyType);
        Assert.False(property.CanWrite);
    }

    // ---- JavaScript modules ---------------------------------------------------------------

    private static string ExplorerJsDirectory => Path.Combine(CoreFixtures.RepoRoot(), "src", "SotoLabs", "wwwroot", "js", "explorer");

    public static TheoryData<string> JsFiles() => new(Directory.GetFiles(ExplorerJsDirectory, "*.js").Select(Path.GetFileName).Order(StringComparer.Ordinal)!);

    private static string Code(string file) => JsSource.StripComments(File.ReadAllText(Path.Combine(ExplorerJsDirectory, file)));

    [Fact]
    public void The_scan_covers_the_explorer_modules()
    {
        var files = Directory.GetFiles(ExplorerJsDirectory, "*.js").Select(Path.GetFileName).ToList();
        Assert.Contains("fs.js", files);
        Assert.Contains("db.js", files);
        Assert.Contains("keys.js", files);
        Assert.Contains("preview.js", files);
    }

    [Theory]
    [MemberData(nameof(JsFiles))]
    public void Comment_stripping_keeps_all_code(string file)
    {
        var raw = File.ReadAllText(Path.Combine(ExplorerJsDirectory, file));
        var code = JsSource.StripComments(raw);
        // Every exported function must survive: a mis-detected string, regex or comment would swallow code.
        var exports = Regex.Matches(raw, @"^export (?:async )?function\*? ?(\w+)", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(exports);
        foreach (var name in exports) Assert.Matches(new Regex(@"^export (?:async )?function\*? ?" + name + @"\b", RegexOptions.Multiline), code);
        Assert.Equal(raw.Count(c => c == '\n'), code.Count(c => c == '\n'));
    }

    [Theory]
    [MemberData(nameof(JsFiles))]
    public void No_module_writes_moves_or_deletes_files(string file)
    {
        var code = Code(file);
        string[] forbidden =
        [
            @"\bcreateWritable\b",           // FileSystemFileHandle.createWritable()
            @"\bcreateSyncAccessHandle\b",   // OPFS writes
            @"\bremoveEntry\b",              // FileSystemDirectoryHandle.removeEntry()
            @"\.move\s*\(",                  // FileSystemHandle.move() (rename / move)
            @"\bshowSaveFilePicker\b",
            @"\b\w*[Hh]andle\s*\.\s*remove\s*\(", // FileSystemHandle.remove()
            @"\bcreate\s*:\s*true\b",        // getFileHandle(name, { create: true }) and friends
            @"\bmode\s*:\s*[""'`]readwrite[""'`]", // read-write permission or picker mode
        ];
        foreach (var pattern in forbidden)
        {
            var match = Regex.Match(code, pattern);
            Assert.False(match.Success, $"{file}: forbidden '{match.Value}' (pattern {pattern})");
        }
    }

    [Theory]
    [MemberData(nameof(JsFiles))]
    public void Handles_are_only_opened_by_name_without_options(string file)
    {
        var code = Code(file);
        foreach (Match call in Regex.Matches(code, @"\.get(?:File|Directory)Handle\s*\("))
        {
            var args = JsSource.Arguments(code, call.Index + call.Length - 1);
            Assert.DoesNotContain(",", args);
            Assert.DoesNotContain("{", args);
        }
    }

    [Theory]
    [MemberData(nameof(JsFiles))]
    public void Pickers_and_permissions_ask_for_read_access_only(string file)
    {
        var code = Code(file);
        foreach (Match call in Regex.Matches(code, @"\.(showDirectoryPicker|showOpenFilePicker|requestPermission|queryPermission)\s*\("))
        {
            var args = JsSource.Arguments(code, call.Index + call.Length - 1);
            Assert.Matches(@"\bmode\s*:\s*""read""", args);
        }
    }

    [Fact]
    public void Only_fs_js_touches_file_handles()
    {
        foreach (var file in new[] { "db.js", "keys.js", "preview.js" })
        {
            var code = Code(file);
            Assert.DoesNotMatch(@"\.get(?:File|Directory)Handle\s*\(", code);
            Assert.DoesNotMatch(@"\bshowDirectoryPicker\b", code);
        }

        Assert.Matches(@"\.getDirectoryHandle\s*\(", Code("fs.js"));
    }

    [Fact]
    public void Readwrite_appears_only_as_an_IndexedDB_transaction_mode()
    {
        foreach (var file in new[] { "fs.js", "keys.js", "preview.js" }) Assert.DoesNotContain("readwrite", Code(file));
        var db = Code("db.js");
        var all = Regex.Matches(db, "readwrite").Count;
        var transactions = Regex.Matches(db, @"\brun\(""\w+"", ""readwrite"",").Count;
        Assert.True(all > 0);
        Assert.Equal(all, transactions);
        Assert.Matches(@"db\.transaction\(store, mode\)", db);
    }

    [Fact]
    public void Notepad_receives_a_copy_without_a_handle()
    {
        Assert.Matches(@"putTransfer\(key, \[\{ handle: null, file \}\]\)", Code("keys.js"));
        Assert.Matches(@"new File\(\[file\]", Code("fs.js"));
    }

    // ---- the comment stripper itself --------------------------------------------------------

    [Theory]
    [InlineData("a(); // removeEntry()\nb();", "a(); \nb();")]
    [InlineData("/* createWritable */x();", " x();")]
    [InlineData("/** multi\n line */y();", " \ny();")]
    [InlineData("s = \"http://x // not a comment\";", "s = \"http://x // not a comment\";")]
    [InlineData("s = '/* nope */';", "s = '/* nope */';")]
    [InlineData("t = `a // ${b} /* c */`;", "t = `a // ${b} /* c */`;")]
    [InlineData("r = /\\/\\/[\"']/g; // c", "r = /\\/\\/[\"']/g; ")]
    [InlineData("r = /[/*]/.test(x); f();", "r = /[/*]/.test(x); f();")]
    [InlineData("x = a / b; // c\ny = c / d;", "x = a / b; \ny = c / d;")]
    [InlineData("return /x\\//.test(s); // c", "return /x\\//.test(s); ")]
    [InlineData("e = \"\\\"\"; // c", "e = \"\\\"\"; ")]
    public void StripComments_handles_strings_templates_and_regexes(string input, string expected) =>
        Assert.Equal(expected, JsSource.StripComments(input));

    [Fact]
    public void Arguments_extracts_a_balanced_argument_list()
    {
        const string code = "dir.getFileHandle(name, { create: (a || b) }); next();";
        Assert.Equal("name, { create: (a || b) }", JsSource.Arguments(code, code.IndexOf('(')));
    }
}

/// <summary>Just enough JavaScript lexing to drop comments without touching strings, templates and regex literals.</summary>
internal static class JsSource
{
    private static readonly HashSet<string> KeywordsBeforeExpression = ["return", "typeof", "case", "do", "else", "in", "of", "new", "delete", "void", "throw", "instanceof", "yield", "await"];

    public static string StripComments(string js)
    {
        var sb = new StringBuilder(js.Length);
        var regexAllowed = true;
        var word = new StringBuilder();
        var i = 0;
        while (i < js.Length)
        {
            var c = js[i];
            var next = i + 1 < js.Length ? js[i + 1] : '\0';

            if (char.IsLetterOrDigit(c) || c is '_' or '$')
            {
                word.Append(c);
                sb.Append(c);
                i++;
                continue;
            }

            if (word.Length > 0)
            {
                regexAllowed = KeywordsBeforeExpression.Contains(word.ToString());
                word.Clear();
            }

            if (c == '/' && next == '/')
            {
                while (i < js.Length && js[i] != '\n') i++;
                continue;
            }

            if (c == '/' && next == '*')
            {
                var end = js.IndexOf("*/", i + 2, StringComparison.Ordinal);
                var stop = end < 0 ? js.Length : end + 2;
                sb.Append(' ');
                sb.Append('\n', js.AsSpan(i, stop - i).Count('\n'));
                i = stop;
                continue;
            }

            if (c is '"' or '\'' or '`')
            {
                var start = i++;
                while (i < js.Length && js[i] != c)
                {
                    if (js[i] == '\\') i++;
                    i++;
                }

                i = Math.Min(i + 1, js.Length);
                sb.Append(js, start, i - start);
                regexAllowed = false;
                continue;
            }

            if (c == '/' && regexAllowed)
            {
                var start = i++;
                var inClass = false;
                while (i < js.Length && js[i] != '\n' && (inClass || js[i] != '/'))
                {
                    if (js[i] == '\\') i++;
                    else if (js[i] == '[') inClass = true;
                    else if (js[i] == ']') inClass = false;
                    i++;
                }

                i = Math.Min(i + 1, js.Length);
                while (i < js.Length && char.IsAsciiLetter(js[i])) i++;
                sb.Append(js, start, i - start);
                regexAllowed = false;
                continue;
            }

            sb.Append(c);
            if (!char.IsWhiteSpace(c)) regexAllowed = c is not (')' or ']' or '}');
            i++;
        }

        return sb.ToString();
    }

    /// <summary>The text between the parenthesis at <paramref name="open"/> and its match.</summary>
    public static string Arguments(string code, int open)
    {
        var depth = 0;
        for (var i = open; i < code.Length; i++)
        {
            if (code[i] == '(') depth++;
            else if (code[i] == ')' && --depth == 0) return code[(open + 1)..i];
        }

        return code[(open + 1)..];
    }
}
