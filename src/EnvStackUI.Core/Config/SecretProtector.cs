using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace EnvStackUI.Core.Config;

/// <summary>
/// Menyediakan enkripsi lokal berbasis Windows DPAPI (CurrentUser) serta redaksi secret otomatis pada log.
/// </summary>
public static partial class SecretProtector
{
    private const string DpapiPrefix = "dpapi:";

    public static string ProtectString(string plainText)
    {
        if (string.IsNullOrEmpty(plainText)) return string.Empty;
        var bytes = Encoding.UTF8.GetBytes(plainText);
        var protectedBytes = ProtectedData.Protect(bytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        return DpapiPrefix + Convert.ToBase64String(protectedBytes);
    }

    public static string UnprotectString(string cipherText)
    {
        if (string.IsNullOrEmpty(cipherText)) return string.Empty;
        if (!cipherText.StartsWith(DpapiPrefix, StringComparison.Ordinal))
        {
            return cipherText;
        }

        var b64 = cipherText[DpapiPrefix.Length..];
        var protectedBytes = Convert.FromBase64String(b64);
        var plainBytes = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(plainBytes);
    }

    /// <summary>
    /// Menyensor token API, password pada argumen/URL, dan header otorisasi sebelum ditulis ke log.
    /// </summary>
    public static string RedactSecrets(string input)
    {
        if (string.IsNullOrEmpty(input)) return input;

        var result = BearerRegex().Replace(input, "$1[REDACTED]");
        result = KeyValueSecretRegex().Replace(result, "$1[REDACTED]");
        result = UrlCredsRegex().Replace(result, "$1[REDACTED]@");
        result = GitHubTokenRegex().Replace(result, "[REDACTED_TOKEN]");
        return result;
    }

    [GeneratedRegex(@"(?i)(Bearer\s+)[A-Za-z0-9\-._~+/]+=*")]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"(?i)((?:password|passwd|pwd|api[_-]?key|token|secret)\s*[:=]\s*)(?:""[^""]*""|'[^']*'|[^\s;,]+)")]
    private static partial Regex KeyValueSecretRegex();

    [GeneratedRegex(@"(?i)(https?://[^:\s/]+:)([^@\s/]+)@")]
    private static partial Regex UrlCredsRegex();

    [GeneratedRegex(@"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}\b")]
    private static partial Regex GitHubTokenRegex();
}
