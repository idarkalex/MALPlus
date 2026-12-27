using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MALPlus.Adapters;
using MALPlus.Adapters.Credentials;
using MALPlus.Models.AdapterModels;
using MALPlus.Models.Enums;
using MALPlus.Models.Models.Anime;
using MALPlus.Models.Models.Notifications;

namespace MALPlus.Services;


public class MauiApplicationDataService : IApplicationDataService
{
    // Settings.* is read from bound property getters (per cell, per bind), and every
    // read used to cost two JNI SharedPreferences round trips plus a few TryParse.
    // Cache the parsed values and drop the entry on write.
    // Accessed from both the UI thread (Settings bindings) and background startup/API tasks.
    private static readonly object Sync = new();
    private static readonly Dictionary<string, object> Cache = new();
    private static readonly Dictionary<string, bool> Missing = new();

#if ANDROID
    private static readonly HashSet<string> CredentialKeys = new HashSet<string>
    {
        "Auth", "UserId", "HummingbirdToken", "ApiToken", "ApiTokenExpires",
        "RefreshToken", "SelectedApiType"
    };

    private static global::Android.Content.ISharedPreferences CredentialPreferences =>
        global::Android.App.Application.Context.GetSharedPreferences(
            "MALPlusCredentials", global::Android.Content.FileCreationMode.Private);

    private static bool IsCredentialKey(string key) => CredentialKeys.Contains(key);
#endif

    public object this[string key]
    {
        get
        {
            lock (Sync)
            {
                if (Cache.TryGetValue(key, out var cached))
                    return cached;
                if (Missing.ContainsKey(key))
                    return null;

                string raw;
                try
                {
#if ANDROID
                    if (IsCredentialKey(key))
                    {
                        if (CredentialPreferences.Contains(key))
                        {
                            raw = CredentialPreferences.GetString(key, null);
                        }
                        else if (Preferences.ContainsKey(key))
                        {
                            raw = Preferences.Get(key, (string)null);
                            if (raw != null)
                            {
                                CredentialPreferences.Edit().PutString(key, raw).Apply();
                                Preferences.Remove(key);
                            }
                        }
                        else
                        {
                            Missing[key] = true;
                            return null;
                        }
                    }
                    else
#endif
                    {
                        if (!Preferences.ContainsKey(key))
                        {
                            Missing[key] = true;
                            return null;
                        }
                        raw = Preferences.Get(key, (string)null);
                    }
                }
                catch (Exception)
                {
                    Missing[key] = true;
                    return null;
                }

                if (raw == null)
                {
                    Missing[key] = true;
                    return null;
                }

                var value = Parse(raw);
                Cache[key] = value;
                return value;
            }
        }
        set
        {
            lock (Sync)
            {
                Cache.Remove(key);
                Missing.Remove(key);
                if (value == null)
                {
#if ANDROID
                    if (IsCredentialKey(key))
                    {
                        CredentialPreferences.Edit().Remove(key).Apply();
                        Preferences.Remove(key);
                    }
                    else
                        Preferences.Remove(key);
#else
                    Preferences.Remove(key);
#endif
                    return;
                }

                var rawValue = (int)Type.GetTypeCode(value.GetType()) + ":" + value;
#if ANDROID
                if (IsCredentialKey(key))
                {
                    CredentialPreferences.Edit().PutString(key, rawValue).Apply();
                    Preferences.Remove(key);
                }
                else
                    Preferences.Set(key, rawValue);
#else
                Preferences.Set(key, rawValue);
#endif
            }
        }
    }

    private static object Parse(string raw)
    {
        var sep = raw.IndexOf(':');
        if (sep > 0 && int.TryParse(raw.Substring(0, sep), out var typeCode))
        {
            var payload = raw.Substring(sep + 1);
            switch ((TypeCode)typeCode)
            {
                case TypeCode.Boolean when bool.TryParse(payload, out var b):
                    return b;
                case TypeCode.Int32 when int.TryParse(payload, out var i):
                    return i;
                case TypeCode.Int64 when long.TryParse(payload, out var l):
                    return l;
                case TypeCode.String:
                    return payload;
            }
        }
        if (bool.TryParse(raw, out var legacyBool))
            return legacyBool;
        if (int.TryParse(raw, out var legacyInt))
            return legacyInt;
        if (long.TryParse(raw, out var legacyLong))
            return legacyLong;
        return raw;
    }

    public object this[RoamingDataTypes key]
    {
        get => this[key.ToString()];
        set => this[key.ToString()] = value;
    }
}

public class MauiPasswordVault : IPasswordVault
{
    private const int ReadTimeoutMs = 4000;

    private static readonly object Sync = new();
    private static readonly Dictionary<string, VaultCredential> Cache = new();
    private static readonly HashSet<string> FailedDomains = new();
    private static int _resetGeneration;
    private static bool _primed;

    public void Add(VaultCredential credential)
    {
        if (credential == null)
            return;
        int gen;
        lock (Sync)
        {
            gen = _resetGeneration;
            Cache[credential.Domain] = credential;
            FailedDomains.Remove(credential.Domain);
        }
        WriteFallbackFile(credential);
        // Deliberately not awaited with a short cap. The first SecureStorage write has to
        // create the Tink keyset in the AndroidKeyStore, which on this device takes well
        // over a second and a half, and abandoning it here is exactly why the app came back
        // logged out on the next cold start even though the tokens were on disk.
        _ = Task.Run(async () =>
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                lock (Sync)
                {
                    if (gen != _resetGeneration)
                        return;
                }
                try
                {
                    await SecureStorage.Default.SetAsync(credential.Domain + "_user", credential.UserName ?? string.Empty);
                    await SecureStorage.Default.SetAsync(credential.Domain + "_pass", credential.Password ?? string.Empty);
                    return;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("MauiAdapters", "MALPLUS vault write attempt " + attempt + " failed: " + ex.GetType().Name);
                    await Task.Delay(400);
                }
            }
        });
    }

    public VaultCredential Get(string domain)
    {
        lock (Sync)
        {
            if (Cache.TryGetValue(domain, out var cached))
                return cached;
            if (FailedDomains.Contains(domain))
            {
                // A read that failed before the fallback mirror existed (or
                // before legacy-data migration landed it) must not poison
                // this domain for the rest of the process: re-check the
                // mirror file once before giving up.
                var retry = TryReadFallbackFile(domain);
                if (retry != null)
                {
                    FailedDomains.Remove(domain);
                    Cache[domain] = retry;
                    return retry;
                }
                throw new Exception("Credential not found.");
            }
        }

        // The encrypted mirror is a plain file in the app sandbox and answers in microseconds,
        // so it is always worth trying before the keystore, which is the part that can hang.
        var credential = TryReadFallbackFile(domain);
        if (credential != null)
        {
            lock (Sync)
                Cache[domain] = credential;
            return credential;
        }

        if (MainThread.IsMainThread)
        {
            // SecureStorage is EncryptedSharedPreferences + Tink + AndroidKeyStore and has been
            // measured taking seconds to fail. Waiting for it here is exactly the freeze that
            // produced "Waited 5001ms for MotionEvent": never block the UI on it. The read is
            // handed to a worker so a later call (or the next launch) gets it from the cache.
            ScheduleBackgroundRead(domain);
            throw new Exception("Credential not found.");
        }

        credential = TryReadSecureStorage(domain);
        lock (Sync)
        {
            if (credential != null)
                Cache[domain] = credential;
            else
                FailedDomains.Add(domain);
        }

        if (credential == null)
            throw new Exception("Credential not found.");
        return credential;
    }

    private static void ScheduleBackgroundRead(string domain)
    {
        _ = Task.Run(() =>
        {
            lock (Sync)
            {
                if (Cache.ContainsKey(domain) || FailedDomains.Contains(domain))
                    return;
            }

            var credential = TryReadSecureStorage(domain);
            lock (Sync)
            {
                if (credential != null)
                    Cache[domain] = credential;
                else
                    FailedDomains.Add(domain);
            }
        });
    }

    /// <summary>
    /// SecureStorage is EncryptedSharedPreferences + Tink + AndroidKeyStore. It does not always
    /// come back: on this device every read and even RemoveAll throws, which is how the MAL session
    /// cookies (the ones the forum endpoints need) got lost on a cold start. The credential is
    /// therefore mirrored into the app private directory, which is sandboxed like the keystore
    /// store, and read back whenever the keystore path yields nothing.
    ///
    /// That mirror used to be three plaintext lines, and line 3 is the real MAL password: the
    /// login is classic basic-auth (NetworkCredential(UserName, Password)), not OAuth, so there is
    /// no refresh token and the password is the only thing that can restore the session. It is
    /// AES-GCM encrypted here instead. The key is a per-install random secret kept in the app's
    /// own preferences, which is not an improvement against code running as this app, but it does
    /// mean the secret no longer sits in the clear in a file that survives in backups, in log
    /// dumps and in any filesystem capture.
    /// </summary>
    private static string FallbackPath(string domain)
    {
        return Path.Combine(FileSystem.AppDataDirectory, "vault_" + domain + ".dat");
    }

    private const string FallbackKeyPrefName = "MALPlus_vault_key";
    private static byte[] _fallbackKey;

    private static byte[] FallbackKey()
    {
        lock (Sync)
        {
            if (_fallbackKey != null)
                return _fallbackKey;

            // Read defensively rather than with Preferences.Get: if any other part of the app ever wrote
            // this name with a different overload, GetString throws through JNI and a key lookup can no
            // longer fail into a crash.
            string stored = null;
            try
            {
                stored = Preferences.Get(FallbackKeyPrefName, (string)null);
            }
            catch (Exception)
            {
                stored = null;
            }

            if (!string.IsNullOrEmpty(stored))
            {
                try
                {
                    var decoded = Convert.FromBase64String(stored);
                    if (decoded.Length == 32)
                    {
                        _fallbackKey = decoded;
                        return decoded;
                    }
                }
                catch (Exception)
                {
                    // Corrupt entry: fall through and mint a fresh key. The old file can no longer be
                    // decrypted, so it is replaced on the next write.
                }
            }

            var key = new byte[32];
            System.Security.Cryptography.RandomNumberGenerator.Fill(key);
            Preferences.Set(FallbackKeyPrefName, Convert.ToBase64String(key));
            _fallbackKey = key;
            return key;
        }
    }

    private static byte[] EncryptFallback(byte[] plaintext)
    {
        // 12-byte nonce is the GCM standard; the 16-byte tag is appended by AesGcm.
        var nonce = new byte[12];
        System.Security.Cryptography.RandomNumberGenerator.Fill(nonce);
        var cipher = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new System.Security.Cryptography.AesGcm(FallbackKey(), 16);
        aes.Encrypt(nonce, plaintext, cipher, tag);

        // MAGIC + nonce + tag + cipher, so a plaintext leftover from an older build is detected
        // instead of being fed to the cipher as if it were valid.
        var magic = System.Text.Encoding.ASCII.GetBytes("MPV1");
        var output = new byte[4 + 12 + 16 + cipher.Length];
        Buffer.BlockCopy(magic, 0, output, 0, 4);
        Buffer.BlockCopy(nonce, 0, output, 4, 12);
        Buffer.BlockCopy(tag, 0, output, 16, 16);
        Buffer.BlockCopy(cipher, 0, output, 32, cipher.Length);
        return output;
    }

    private static byte[] DecryptFallback(byte[] input)
    {
        if (input == null || input.Length < 32)
            return null;
        var magic = System.Text.Encoding.ASCII.GetString(input, 0, 4);
        if (magic != "MPV1")
            return null;

        var nonce = new byte[12];
        var tag = new byte[16];
        Buffer.BlockCopy(input, 4, nonce, 0, 12);
        Buffer.BlockCopy(input, 16, tag, 0, 16);
        var cipher = new byte[input.Length - 32];
        Buffer.BlockCopy(input, 32, cipher, 0, cipher.Length);

        var plain = new byte[cipher.Length];
        using var aes = new System.Security.Cryptography.AesGcm(FallbackKey(), 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }

    private static void WriteFallbackFile(VaultCredential credential)
    {
        try
        {
            var plaintext = System.Text.Encoding.UTF8.GetBytes(
                (credential.Domain ?? string.Empty) + "\n" +
                (credential.UserName ?? string.Empty) + "\n" +
                (credential.Password ?? string.Empty));
            File.WriteAllBytes(FallbackPath(credential.Domain), EncryptFallback(plaintext));
        }
        catch (Exception ex)
        {
            AppLog.Warn("MauiAdapters", "MALPLUS vault fallback write failed: " + ex.GetType().Name);
        }
    }

    private static VaultCredential TryReadFallbackFile(string domain)
    {
        try
        {
            var path = FallbackPath(domain);
            if (!File.Exists(path))
                return null;
            var plain = DecryptFallback(File.ReadAllBytes(path));
            if (plain == null)
            {
                // Either a pre-encryption build left it in the clear, or the key was regenerated.
                // Both mean the stored bytes are unusable, so drop them rather than keep a file
                // that cannot be read and looks like a valid cache hit.
                File.Delete(path);
                return null;
            }

            var lines = System.Text.Encoding.UTF8.GetString(plain).Split('\n');
            if (lines.Length < 3 || string.IsNullOrEmpty(lines[1]))
                return null;
            Console.WriteLine("MALPLUS vault recovered " + domain + " from the private file store");
            return new VaultCredential(domain, lines[1], lines[2]);
        }
        catch (Exception ex)
        {
            AppLog.Warn("MauiAdapters", "MALPLUS vault fallback read failed: " + ex.GetType().Name);
            return null;
        }
    }

    private static void DeleteFallbackFiles()
    {
        try
        {
            foreach (var domain in new[] { "MALPlus", "MALPlusHum", "MALPlusWebSession", "MALPlusApiToken", "MALPlusRefreshToken" })
            {
                var path = FallbackPath(domain);
                if (File.Exists(path))
                    File.Delete(path);
            }
            Preferences.Remove(FallbackKeyPrefName);
            lock (Sync)
                _fallbackKey = null;
        }
        catch (Exception ex)
        {
            AppLog.Warn("MauiAdapters", "MALPLUS vault fallback delete failed: " + ex.GetType().Name);
        }
    }

    /// <summary>
    /// SecureStorage is EncryptedSharedPreferences + Tink + AndroidKeyStore. Two ways it
    /// takes the whole app down, both seen on device after a reinstall:
    /// (1) the keystore entry is gone, so decrypt throws AEADBadTagException, and because
    ///     this runs under a WebView navigation callback the exception is unhandled and
    ///     kills the process;
    /// (2) the old code did Task.Run(...).Result, so the UI thread waited on a task that
    ///     needs the very looper it was blocking. That is the ANR: main thread parked,
    ///     zero CPU, "Waited 5000ms for MotionEvent".
    /// So: never block longer than ReadTimeoutMs, cache every read, and treat a broken
    /// keystore as "no credential" instead of a crash.
    /// </summary>
    private static VaultCredential TryReadSecureStorage(string domain)
    {
        if (!_primed)
        {
            _primed = true;
            if (!string.Equals(domain, "MALPlus", StringComparison.Ordinal))
                Task.Run(() => TryReadSecureStorage("MALPlus"));
        }
        try
        {
            var read = Task.Run(() =>
            {
                var user = SecureStorage.Default.GetAsync(domain + "_user").GetAwaiter().GetResult();
                var pass = SecureStorage.Default.GetAsync(domain + "_pass").GetAwaiter().GetResult();
                return new VaultCredential(domain, user, pass);
            });
            if (!read.Wait(ReadTimeoutMs))
            {
                Console.WriteLine("MALPLUS vault read timed out for " + domain);
                return null;
            }
            var result = read.Result;
            return string.IsNullOrEmpty(result?.UserName) ? null : result;
        }
        catch (Exception ex)
        {
            // Most likely AEADBadTagException/KeyStoreException after a reinstall: the
            // stored ciphertext can never be decrypted again. Drop it so the next login
            // starts from a clean store instead of failing forever.
            AppLog.Warn("MauiAdapters", "MALPLUS vault read failed for " + domain + ": " + ex.GetType().Name);
            TryResetBrokenStore();
            return null;
        }
    }

    private static void TryResetBrokenStore()
    {
        // Cleanup only. It used to be Task.Run(...).Wait(ReadTimeoutMs) from inside the read
        // failure path, which doubled the worst-case stall to eight seconds before the caller
        // got an answer. The store is dropped in the background instead.
        _ = Task.Run(() =>
        {
            try
            {
                SecureStorage.Default.RemoveAll();
            }
            catch (Exception ex)
            {
                AppLog.Warn("MauiAdapters", "MALPLUS vault reset failed: " + ex.GetType().Name);
            }
        });
    }

    public void Reset()
    {
        lock (Sync)
        {
            _resetGeneration++;
            Cache.Clear();
            FailedDomains.Clear();
        }
        DeleteFallbackFiles();
        _ = Task.Run(async () =>
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    SecureStorage.Default.RemoveAll();
                    return;
                }
                catch (Exception ex)
                {
                    AppLog.Warn("MauiAdapters", "MALPLUS vault reset attempt " + attempt + " failed: " + ex.GetType().Name);
                    await Task.Delay(400);
                }
            }
        });
    }
}
