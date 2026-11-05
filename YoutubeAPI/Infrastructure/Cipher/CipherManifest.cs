// Ported from YoutubeExplode (https://github.com/Tyrrrz/YoutubeExplode)
// Licensed under the MIT License.

namespace YoutubeAPI.Infrastructure.Cipher;

internal sealed class CipherManifest(string? signatureTimestamp, IReadOnlyList<ICipherOperation> operations)
{
    public string? SignatureTimestamp { get; } = signatureTimestamp;

    public IReadOnlyList<ICipherOperation> Operations { get; } = operations;

    public string Decipher(string input)
    {
        var result = input;
        foreach (var op in Operations)
        {
            result = op.Decipher(result);
        }
        return result;
    }
}
