using System.Security.Cryptography;
using System.Text;
using GeminiCodingAgent.Infrastructure.Options;
using Microsoft.IdentityModel.Tokens;

namespace GeminiCodingAgent.Infrastructure.Security;

/// <summary>The HMAC key used to sign and validate access tokens.</summary>
public sealed class JwtSigningKey
{
    private const int MinKeyBytes = 32;

    private JwtSigningKey(byte[] key) => Key = new SymmetricSecurityKey(key);

    public SymmetricSecurityKey Key { get; }

    /// <summary>
    /// Uses the configured key if there is one; otherwise reads (or creates) a random key file in the
    /// data folder, so tokens stay valid across restarts without any manual setup.
    /// </summary>
    public static JwtSigningKey Load(JwtOptions options, string dataRoot)
    {
        if (!string.IsNullOrEmpty(options.SigningKey))
        {
            var configured = Encoding.UTF8.GetBytes(options.SigningKey);
            if (configured.Length < MinKeyBytes)
            {
                throw new InvalidOperationException($"Auth:Jwt:SigningKey must be at least {MinKeyBytes} bytes.");
            }

            return new JwtSigningKey(configured);
        }

        var keyDirectory = Path.Combine(dataRoot, "keys");
        var keyFile = Path.Combine(keyDirectory, "jwt-signing.key");
        if (File.Exists(keyFile))
        {
            var existing = Convert.FromBase64String(File.ReadAllText(keyFile).Trim());
            if (existing.Length >= MinKeyBytes)
            {
                return new JwtSigningKey(existing);
            }
        }

        Directory.CreateDirectory(keyDirectory);
        var key = RandomNumberGenerator.GetBytes(64);
        File.WriteAllText(keyFile, Convert.ToBase64String(key));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(keyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return new JwtSigningKey(key);
    }
}
