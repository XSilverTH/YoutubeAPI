// Ported from YoutubeExplode (https://github.com/Tyrrrz/YoutubeExplode)
// Licensed under the MIT License.

namespace YoutubeAPI.Infrastructure.Cipher;

internal sealed class ReverseCipherOperation : ICipherOperation
{
    public string Decipher(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        var chars = input.ToCharArray();
        Array.Reverse(chars);
        return new string(chars);
    }
}
