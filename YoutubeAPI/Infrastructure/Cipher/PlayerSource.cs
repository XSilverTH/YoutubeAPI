// Ported from YoutubeExplode (https://github.com/Tyrrrz/YoutubeExplode)
// Licensed under the MIT License.

using System.Globalization;
using System.Text.RegularExpressions;

namespace YoutubeAPI.Infrastructure.Cipher;

internal sealed partial class PlayerSource(string content)
{
    [GeneratedRegex(@"(?:signatureTimestamp|sts)\s*[:=]\s*(\d{4,6})")]
    private static partial Regex SignatureTimestampRegex();

    [GeneratedRegex(@"(?:var\s+)?[$_\w]+\s*=\s*function\([$_\w]+\)\s*\{\s*([$_\w]+)\s*=\s*\1\.split\(['""]{2}\);.*?return\s+\1\.join\(['""]{2}\);?\s*\}", RegexOptions.Singleline)]
    private static partial Regex CipherCallsiteRegex();

    [GeneratedRegex(@"([$_\w]+)\.[$_\w]+\([$_\w]+(?:,\s*\d+)?\);")]
    private static partial Regex CipherContainerNameRegex();

    [GeneratedRegex(@"([$_\w]+)\s*:\s*function\([$_\w]+,\s*[$_\w]+\)\s*\{+[^}]*?%[^}]*?\}", RegexOptions.Singleline)]
    private static partial Regex SwapFuncRegex();

    [GeneratedRegex(@"([$_\w]+)\s*:\s*function\([$_\w]+,\s*[$_\w]+\)\s*\{+[^}]*?splice[^}]*?\}", RegexOptions.Singleline)]
    private static partial Regex SpliceFuncRegex();

    [GeneratedRegex(@"([$_\w]+)\s*:\s*function\([$_\w]+\)\s*\{+[^}]*?reverse[^}]*?\}", RegexOptions.Singleline)]
    private static partial Regex ReverseFuncRegex();

    [GeneratedRegex(@"[$_\w]+\.([$_\w]+)\([$_\w]+,\s*(\d+)\)")]
    private static partial Regex StatementWithIndexRegex();

    [GeneratedRegex(@"[$_\w]+\.([$_\w]+)\([$_\w]+\)")]
    private static partial Regex StatementNoIndexRegex();

    [GeneratedRegex(@"var\s+([$_\w]+)\s*=\s*\{(?:[^{}]|\{[^}]*\})*\}", RegexOptions.Singleline)]
    private static partial Regex CipherDefinitionRegex();

    public string Content => content;

    public CipherManifest? CipherManifest => ExtractCipherManifest();

    public static PlayerSource Parse(string raw) => new(raw);

    private CipherManifest? ExtractCipherManifest()
    {
        if (string.IsNullOrWhiteSpace(content))
            return null;

        var stsMatch = SignatureTimestampRegex().Match(content);
        var signatureTimestamp = stsMatch.Success ? stsMatch.Groups[1].Value : null;

        var operations = new List<ICipherOperation>();
        var cipherCallsiteMatch = CipherCallsiteRegex().Match(content);
        if (!cipherCallsiteMatch.Success)
            return new CipherManifest(signatureTimestamp, operations);
        var cipherCallsite = cipherCallsiteMatch.Groups[0].Value;
        var cipherContainerMatch = CipherContainerNameRegex().Match(cipherCallsite);
        if (!cipherContainerMatch.Success)
            return null;

        var cipherContainerName = cipherContainerMatch.Groups[1].Value;
        string? cipherDefinition = null;
        foreach (Match candidate in CipherDefinitionRegex().Matches(content))
        {
            if (candidate.Groups[1].ValueSpan.SequenceEqual(cipherContainerName))
            {
                cipherDefinition = candidate.Value;
                break;
            }
        }

        if (cipherDefinition is null)
            return null;
        var swapMatch = SwapFuncRegex().Match(cipherDefinition);
        var swapFuncName = swapMatch.Success ? swapMatch.Groups[1].Value : null;

        var spliceMatch = SpliceFuncRegex().Match(cipherDefinition);
        var spliceFuncName = spliceMatch.Success ? spliceMatch.Groups[1].Value : null;

        var reverseMatch = ReverseFuncRegex().Match(cipherDefinition);
        var reverseFuncName = reverseMatch.Success ? reverseMatch.Groups[1].Value : null;

        foreach (var statement in cipherCallsite.Split(';'))
        {
            var matchWithIndex = StatementWithIndexRegex().Match(statement);
            if (matchWithIndex.Success)
            {
                var calledName = matchWithIndex.Groups[1].Value;
                if (!int.TryParse(matchWithIndex.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                    continue;

                if (string.Equals(calledName, swapFuncName, StringComparison.Ordinal))
                    operations.Add(new SwapCipherOperation(index));
                else if (string.Equals(calledName, spliceFuncName, StringComparison.Ordinal))
                    operations.Add(new SpliceCipherOperation(index));
                else if (string.Equals(calledName, reverseFuncName, StringComparison.Ordinal))
                    operations.Add(new ReverseCipherOperation());
            }
            else
            {
                var matchNoIndex = StatementNoIndexRegex().Match(statement);
                if (matchNoIndex.Success)
                {
                    var calledName = matchNoIndex.Groups[1].Value;
                    if (string.Equals(calledName, reverseFuncName, StringComparison.Ordinal))
                        operations.Add(new ReverseCipherOperation());
                }
            }
        }

        return new CipherManifest(signatureTimestamp, operations);
    }
}
