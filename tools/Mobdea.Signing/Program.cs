using System.Security.Cryptography;
using System.Text;

if (args.Length < 2) return Usage();

var command = args[0].ToLowerInvariant();
try
{
    switch (command)
    {
        case "new-key":
        {
            var (publicPath, privatePath, force) = ParseKeyArgs(args);
            if (File.Exists(privatePath) && !force)
            {
                Console.Error.WriteLine("Private key already exists. Pass --force to replace it.");
                return 3;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(publicPath))!);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(privatePath))!);
            using var rsa = RSA.Create(3072);
            File.WriteAllText(privatePath, rsa.ExportPkcs8PrivateKeyPem(), new UTF8Encoding(false));
            File.WriteAllText(publicPath, rsa.ExportSubjectPublicKeyInfoPem(), new UTF8Encoding(false));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(privatePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            Console.WriteLine($"Public key : {publicPath}");
            Console.WriteLine($"Private key: {privatePath} (keep secret)");
            return 0;
        }
        case "sign":
        {
            var (manifestPath, privatePath, signaturePath) = ParseSignArgs(args);
            var bytes = File.ReadAllBytes(manifestPath);
            using var rsa = RSA.Create();
            rsa.ImportFromPem(File.ReadAllText(privatePath));
            var signature = rsa.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            File.WriteAllText(signaturePath, Convert.ToBase64String(signature), new UTF8Encoding(false));
            Console.WriteLine($"Signed {manifestPath}");
            Console.WriteLine($"Signature: {signaturePath}");
            return 0;
        }
        case "verify":
        {
            var (manifestPath, publicPath, signaturePath) = ParseVerifyArgs(args);
            var bytes = File.ReadAllBytes(manifestPath);
            var signature = Convert.FromBase64String(File.ReadAllText(signaturePath).Trim());
            using var rsa = RSA.Create();
            rsa.ImportFromPem(File.ReadAllText(publicPath));
            var valid = rsa.VerifyData(bytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            Console.WriteLine(valid ? "Signature valid." : "Signature INVALID.");
            return valid ? 0 : 1;
        }
        default:
            return Usage();
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

static int Usage()
{
    Console.Error.WriteLine("Mobdea signing utility");
    Console.Error.WriteLine("  new-key  --public <pem> --private <pem> [--force]");
    Console.Error.WriteLine("  sign     --manifest <json> --key <private.pem> [--signature <sig>]");
    Console.Error.WriteLine("  verify   --manifest <json> --public <public.pem> --signature <sig>");
    return 64;
}

static (string Public, string Private, bool Force) ParseKeyArgs(string[] args)
{
    string? pub = null, priv = null;
    var force = false;
    for (var i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--public": pub = args[++i]; break;
            case "--private": priv = args[++i]; break;
            case "--force": force = true; break;
        }
    }
    if (pub is null || priv is null) throw new ArgumentException("Both --public and --private are required.");
    return (pub, priv, force);
}

static (string Manifest, string Key, string Signature) ParseSignArgs(string[] args)
{
    string? manifest = null, key = null, sig = null;
    for (var i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--manifest": manifest = args[++i]; break;
            case "--key": key = args[++i]; break;
            case "--signature": sig = args[++i]; break;
        }
    }
    if (manifest is null || key is null) throw new ArgumentException("Both --manifest and --key are required.");
    return (manifest, key, sig ?? manifest + ".sig");
}

static (string Manifest, string Public, string Signature) ParseVerifyArgs(string[] args)
{
    string? manifest = null, pub = null, sig = null;
    for (var i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--manifest": manifest = args[++i]; break;
            case "--public": pub = args[++i]; break;
            case "--signature": sig = args[++i]; break;
        }
    }
    if (manifest is null || pub is null || sig is null)
        throw new ArgumentException("--manifest, --public and --signature are required.");
    return (manifest, pub, sig);
}
