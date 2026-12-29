using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Modding;
using UnityEngine;
using UnityEngine.Networking;

namespace BossPartyLoader;

/// <summary>
/// Starts the newest version of Boss Party: the one in this file, the one downloaded earlier or a newer one from the
/// internet. Only versions with a valid signature of the author are started. Without internet the last one is used.
/// </summary>
public class BossPartyMod : Mod {
    private const string Url = "https://github.com/bear-is/boss-party/releases/latest/download/";
    /// <summary>The time in seconds that the start of the game waits for the internet at most.</summary>
    private const float CheckTime = 4f, DownloadTime = 15f;
    private const int MaxSize = 5 * 1024 * 1024;

    private string _version = "?";

    public BossPartyMod() : base("Boss Party") { }
    public override string GetVersion() => _version;

    public override void Initialize() {
        var builtIn = new Core(Resource("manifest.txt"), Resource("core.bin"));
        var folder = Path.Combine(Path.GetDirectoryName(typeof(BossPartyMod).Assembly.Location)!, "Downloaded");
        var best = builtIn;
        try {
            if (File.Exists(Path.Combine(folder, "core.bin"))) {
                var saved = new Core(File.ReadAllBytes(Path.Combine(folder, "manifest.txt")), File.ReadAllBytes(Path.Combine(folder, "core.bin")));
                if (!saved.IsValid(PublicKey)) LogWarn("The downloaded version has no valid signature, ignoring it");
                else if (saved.Version > best.Version) best = saved;
            }
        } catch (Exception e) { LogWarn($"Could not read the downloaded version: {e.Message}"); }

        try {
            if (Update(best.Version, folder) is { } newer) best = newer;
        } catch (Exception e) { LogWarn($"Could not look for a newer version: {e.Message}"); }

        if (!Start(best) && best != builtIn) Start(builtIn);
    }

    private bool Start(Core core) {
        try {
            Assembly.Load(core.Code).GetType("BossParty.BossParty", true).GetMethod("Start")!.Invoke(null, null);
            _version = core.Version.ToString(3);
            Log($"Started version {_version}");
            return true;
        } catch (Exception e) {
            LogError($"Version {core.Version} did not start: {e.InnerException ?? e}");
            return false;
        }
    }

    private Core Update(Version current, string folder) {
        var url = Environment.GetEnvironmentVariable("BOSSPARTY_URL") ?? Url;
        var manifest = Download(url + "manifest.txt", CheckTime);
        if (manifest == null) return null;
        var offered = new Core(manifest, null);
        if (offered.Version <= current) { Log("This is the newest version"); return null; }
        var code = Download(url + "core.bin", DownloadTime);
        if (code == null) return null;
        var core = new Core(manifest, code);
        if (!core.IsValid(PublicKey)) { LogWarn($"Version {core.Version} has no valid signature, ignoring it"); return null; }
        try {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "core.bin"), code);
            File.WriteAllBytes(Path.Combine(folder, "manifest.txt"), manifest);
        } catch (Exception e) { LogWarn($"Could not keep the new version: {e.Message}"); }
        Log($"Updated from {current} to {core.Version}");
        return core;
    }

    /// <summary>The add-on has to be there before HKMP starts, so this waits instead of going on in the background.</summary>
    private byte[] Download(string url, float seconds) {
        using var request = UnityWebRequest.Get(url);
        request.timeout = Mathf.CeilToInt(seconds);
        request.SendWebRequest();
        for (var start = Time.realtimeSinceStartup; !request.isDone; Thread.Sleep(10)) {
            if (Time.realtimeSinceStartup - start <= seconds && request.downloadedBytes <= MaxSize) continue;
            request.Abort();
            Log("No answer about new versions");
            return null;
        }
        if (request.result == UnityWebRequest.Result.Success) return request.downloadHandler.data;
        Log($"No new version: {request.error}");
        return null;
    }

    private static string PublicKey => Encoding.UTF8.GetString(Resource("public.xml"));

    private static byte[] Resource(string name) {
        using var stream = typeof(BossPartyMod).Assembly.GetManifestResourceStream(name)!;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>Code with its manifest, which has three lines: version, SHA-256 of the code and signature of both.</summary>
    private sealed class Core {
        public readonly Version Version;
        public readonly byte[] Code;
        private readonly string _hash, _signature;

        public Core(byte[] manifest, byte[] code) {
            var lines = Encoding.UTF8.GetString(manifest).Replace("\r", "").Split('\n');
            Version = new Version(lines[0]);
            _hash = lines[1];
            _signature = lines[2];
            Code = code;
        }

        public bool IsValid(string key) {
            using var sha = SHA256.Create();
            if (BitConverter.ToString(sha.ComputeHash(Code)).Replace("-", "").ToLowerInvariant() != _hash) return false;
            using var rsa = new RSACryptoServiceProvider();
            rsa.FromXmlString(key);
            return rsa.VerifyData(Encoding.UTF8.GetBytes($"{Version}\n{_hash}"), CryptoConfig.MapNameToOID("SHA256"), Convert.FromBase64String(_signature));
        }
    }
}
