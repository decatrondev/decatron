using System.Security.Cryptography;
using System.Text;

namespace Decatron.Data.Encryption
{
    public static class TokenEncryption
    {
        public static string Encrypt(string plaintext, string key)
        {
            if (string.IsNullOrEmpty(plaintext)) return plaintext;

            var keyBytes = DeriveKey(key);
            using var aes = Aes.Create();
            aes.Key = keyBytes;
            aes.GenerateIV();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            using var encryptor = aes.CreateEncryptor();
            var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
            var cipherBytes = encryptor.TransformFinalBlock(plaintextBytes, 0, plaintextBytes.Length);

            // IV + ciphertext → Base64
            var result = new byte[aes.IV.Length + cipherBytes.Length];
            Buffer.BlockCopy(aes.IV, 0, result, 0, aes.IV.Length);
            Buffer.BlockCopy(cipherBytes, 0, result, aes.IV.Length, cipherBytes.Length);

            return "ENC:" + Convert.ToBase64String(result);
        }

        /// <summary>
        /// Clave con la que se cifran los tokens: TokenEncryption:Key si existe; si no, JwtSettings:SecretKey
        /// (comportamiento anterior). Separadas para que rotar la clave de JWT no deje ilegibles los tokens guardados.
        /// </summary>
        public static string KeyFrom(Microsoft.Extensions.Configuration.IConfiguration? configuration)
        {
            var k = configuration?["TokenEncryption:Key"];
            return !string.IsNullOrEmpty(k) ? k : (configuration?["JwtSettings:SecretKey"] ?? "");
        }

        private static string[] _fallbackKeys = Array.Empty<string>();

        /// <summary>
        /// Claves anteriores que solo se usan para LEER (nunca para cifrar): la de JWT y TokenEncryption:PreviousKeys.
        /// Se registra una vez al arrancar.
        /// </summary>
        public static void ConfigureFallbackKeys(Microsoft.Extensions.Configuration.IConfiguration configuration)
        {
            var keys = new List<string>();
            var jwt = configuration["JwtSettings:SecretKey"];
            if (!string.IsNullOrEmpty(jwt)) keys.Add(jwt);
            foreach (var child in configuration.GetSection("TokenEncryption:PreviousKeys").GetChildren())
                if (!string.IsNullOrEmpty(child.Value)) keys.Add(child.Value);
            _fallbackKeys = keys.Distinct().ToArray();
        }

        public static string Decrypt(string ciphertext, string key)
        {
            if (string.IsNullOrEmpty(ciphertext)) return ciphertext;

            // If not encrypted (legacy plaintext data), return as-is
            if (!ciphertext.StartsWith("ENC:"))
                return ciphertext;

            // Por capas: un valor que no se pudo abrir pudo volver a guardarse cifrado encima (ENC: dentro de ENC:).
            // Se prueba la clave actual y luego las anteriores; si ninguna abre, se devuelve tal cual (legado).
            var current = ciphertext;
            for (var depth = 0; depth < 4 && current.StartsWith("ENC:"); depth++)
            {
                string? opened = TryDecrypt(current, key);
                if (opened == null)
                    foreach (var fk in _fallbackKeys)
                        if (fk != key && (opened = TryDecrypt(current, fk)) != null) break;
                if (opened == null) break;
                current = opened;
            }
            return current;
        }

        private static string? TryDecrypt(string ciphertext, string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            try
            {
                var data = Convert.FromBase64String(ciphertext.Substring(4));
                if (data.Length <= 16) return null;
                var keyBytes = DeriveKey(key);

                using var aes = Aes.Create();
                aes.Key = keyBytes;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;

                // Extract IV (first 16 bytes)
                var iv = new byte[16];
                Buffer.BlockCopy(data, 0, iv, 0, 16);
                aes.IV = iv;

                var cipher = new byte[data.Length - 16];
                Buffer.BlockCopy(data, 16, cipher, 0, cipher.Length);

                using var decryptor = aes.CreateDecryptor();
                var plainBytes = decryptor.TransformFinalBlock(cipher, 0, cipher.Length);
                // Una clave equivocada a veces pasa el relleno y da basura: se exige UTF-8 válido y sin caracteres de control
                var text = new UTF8Encoding(false, true).GetString(plainBytes);
                foreach (var ch in text)
                    if (ch < 32) return null;
                return text;
            }
            catch
            {
                return null;
            }
        }

        private static byte[] DeriveKey(string key)
        {
            return SHA256.HashData(Encoding.UTF8.GetBytes(key));
        }
    }
}
