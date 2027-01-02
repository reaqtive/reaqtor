// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Tests;

/// <summary>
/// Compares serialized values with a golden file: an embedded text resource with one "name => value" line per case.
/// The files pin the persisted format, so existing checkpoints stay readable. Only change them on purpose.
/// </summary>
internal static partial class GoldenFile
{
    private const string Separator = " => ";

    /// <summary>
    /// Reads the golden file with the specified name.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Read(string fileName)
    {
        var assembly = Assembly.GetExecutingAssembly();

        using var stream = assembly.GetManifestResourceStream(assembly.GetName().Name + ".Data." + fileName);

        Assert.IsNotNull(stream, $"{fileName} is not embedded in the test assembly.");

        using var reader = new StreamReader(stream);

        var result = new Dictionary<string, string>();

        while (reader.ReadLine() is { } line)
        {
            var i = line.IndexOf(Separator, StringComparison.Ordinal);
            result.Add(line[..i], line[(i + Separator.Length)..]);
        }

        return result;
    }

    /// <summary>
    /// Asserts that the golden file has exactly the specified cases. If not, the actual cases are written to a file
    /// that can replace the golden file when the change is intended. In that case, move the old lines to the matching
    /// "*.Old.txt" file, so the tests keep checking that existing checkpoints can be read.
    /// </summary>
    /// <param name="fileName">The name of the golden file.</param>
    /// <param name="actual">The actual cases.</param>
    /// <param name="ignoreAssemblyVersions">
    /// If true, differences in assembly versions are ignored. Serialized expressions contain these versions, which change
    /// with the target framework. Lengths that precede an expression still have to match, so this only works for versions
    /// with the same number of digits.
    /// </param>
    public static void AssertMatches(string fileName, IEnumerable<KeyValuePair<string, string>> actual, bool ignoreAssemblyVersions = false)
    {
        var actualCases = actual.ToDictionary(kv => kv.Key, kv => kv.Value);

        Assert.IsNotEmpty(actualCases);

        var expectedCases = Read(fileName);

        var differences = expectedCases.Keys.Union(actualCases.Keys)
            .Where(name => Normalize(expectedCases.GetValueOrDefault(name)) != Normalize(actualCases.GetValueOrDefault(name)))
            .ToArray();

        if (differences.Length > 0)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "ActualGoldenFiles", fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, string.Concat(actualCases.Select(kv => kv.Key + Separator + kv.Value + "\n")));

            var first = differences[0];
            Assert.Fail($"{differences.Length} case(s) differ from {fileName}: {string.Join(", ", differences.Take(10))}.\nFirst expected: {expectedCases.GetValueOrDefault(first)}\nFirst actual:   {actualCases.GetValueOrDefault(first)}\nAll actual cases: {path}\nIf the change is intended, move the old lines to the matching *.Old.txt file, so the tests still read them.");
        }

        string Normalize(string value) => value == null || !ignoreAssemblyVersions ? value : AssemblyVersion().Replace(value, ", Version=*, Culture=");
    }

    /// <summary>
    /// Encodes bytes as one line of text: printable ASCII is kept, and other bytes are written as \xNN.
    /// </summary>
    public static string Encode(byte[] bytes)
    {
        var sb = new StringBuilder(bytes.Length);

        foreach (var b in bytes)
        {
            _ = b is >= 0x20 and < 0x7F and not (byte)'\\' ? sb.Append((char)b) : sb.Append("\\x").Append(b.ToString("X2"));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Decodes text produced by <see cref="Encode"/>.
    /// </summary>
    public static byte[] Decode(string text)
    {
        var bytes = new List<byte>(text.Length);

        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                bytes.Add(Convert.ToByte(text.Substring(i + 2, 2), 16));
                i += 3;
            }
            else
            {
                bytes.Add((byte)text[i]);
            }
        }

        return [.. bytes];
    }

    [GeneratedRegex(@", Version=\d+\.\d+\.\d+\.\d+, Culture=")]
    private static partial Regex AssemblyVersion();
}
