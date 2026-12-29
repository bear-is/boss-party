// sign <core.dll> <dist folder> <key folder> : writes core.bin, manifest.txt and public.xml. Makes the key the first time.
using System.Security.Cryptography; using System.Text; using System.Diagnostics;
var (dll, dist, keys) = (args[0], args[1], args[2]); var secret = Path.Combine(keys, "private.xml");
using var rsa = RSA.Create(3072);
if (File.Exists(secret)) rsa.FromXmlString(File.ReadAllText(secret));
else { Directory.CreateDirectory(keys, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); File.WriteAllText(secret, rsa.ToXmlString(true)); File.SetUnixFileMode(secret, UnixFileMode.UserRead | UnixFileMode.UserWrite); Console.WriteLine("made a new key"); }
var code = File.ReadAllBytes(dll); var version = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(args[3]), "ModVersion = \"([0-9.]+)\"").Groups[1].Value;
var hash = Convert.ToHexString(SHA256.HashData(code)).ToLowerInvariant();
var sig = Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes($"{version}\n{hash}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
Directory.CreateDirectory(dist); File.WriteAllBytes(Path.Combine(dist, "core.bin"), code); File.WriteAllText(Path.Combine(dist, "manifest.txt"), $"{version}\n{hash}\n{sig}\n"); File.WriteAllText(Path.Combine(dist, "public.xml"), rsa.ToXmlString(false));
Console.WriteLine($"signed {version}");
