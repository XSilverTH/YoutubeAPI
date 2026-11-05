// Ported from YoutubeExplode (https://github.com/Tyrrrz/YoutubeExplode)
// Licensed under the MIT License.

namespace YoutubeAPI.Infrastructure.Cipher;

internal sealed class SpliceCipherOperation(int index) : ICipherOperation
{
    public int Index { get; } = index;

    public string Decipher(string input)
    {
        if (string.IsNullOrEmpty(input) || Index < 0)
            return input;

        return Index >= input.Length ? string.Empty : input[Index..];
    }
}
