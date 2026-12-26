using System.Security.Cryptography;
using System.Text;

namespace Circus.Api.Security;

// A plain hash is enough because keys are random and long. It would not be for a password.
public static class ApiKeys
{
    public static string Hash(string apiKey) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));

    public static bool IsHash(string value) =>
        value.Length == SHA256.HashSizeInBytes * 2 && value.All(char.IsAsciiHexDigit);
}
