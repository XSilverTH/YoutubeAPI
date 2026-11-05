// Ported from YoutubeExplode (https://github.com/Tyrrrz/YoutubeExplode)
// Licensed under the MIT License.

namespace YoutubeAPI.Infrastructure.Cipher;

internal interface ICipherOperation
{
    string Decipher(string input);
}
