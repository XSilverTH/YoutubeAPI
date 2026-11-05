// Ported from YoutubeExplode (https://github.com/Tyrrrz/YoutubeExplode)
// Licensed under the MIT License.

using System.Text;

namespace YoutubeAPI.Infrastructure.Cipher;

internal sealed class SwapCipherOperation(int index) : ICipherOperation
{
    public int Index { get; } = index;

    public string Decipher(string input)
    {
        if (string.IsNullOrEmpty(input) || Index < 0 || Index >= input.Length)
            return input;

        var sb = new StringBuilder(input);
        var temp = sb[0];
        sb[0] = sb[Index];
        sb[Index] = temp;
        return sb.ToString();
    }
}
