using System.Security.Cryptography;
using System.Text;

namespace Business.Services
{
    /// <summary>
    /// Refresh tokens are stored as SHA-256 hashes, never as the token itself.
    /// A leaked database then does not hand out working session keys.
    /// </summary>
    public static class RefreshTokenHasher
    {
        public static string Hash(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));   // 64 hex characters
    }
}