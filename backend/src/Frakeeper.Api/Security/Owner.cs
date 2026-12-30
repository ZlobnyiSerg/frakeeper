using System.Security.Cryptography;
using System.Text;
using Frakeeper.Infrastructure.Storage;
using Microsoft.AspNetCore.Identity;

namespace Frakeeper.Api.Security;

internal interface IOwner
{
    bool Generated { get; }
    bool Accepts(string password);
}

internal sealed class Owner : IOwner
{
    private readonly PasswordHasher<Owner> hasher = new();
    private readonly string hash;
    public bool Generated { get; }

    public Owner(StorageLayout storage, IConfiguration config)
    {
        var configured = config["Frakeeper:Password"];
        var path = config["Frakeeper:PasswordFile"];
        if (path != null && configured != null)
            throw new InvalidOperationException("Choose a password file or an environment password, not both.");

        Generated = path == null && configured == null;
        if (Generated)
        {
            path = StorageLayout.Resolve(storage.State, "owner-password.txt");
            if (!File.Exists(path))
            {
                var secret = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows())
                    options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using var output = new FileStream(path, options);
                output.Write(Encoding.UTF8.GetBytes(secret));
            }
        }
        var password = path != null ? File.ReadAllText(path).TrimEnd('\r', '\n') : configured!;
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 512)
            throw new InvalidOperationException("Set an owner password of 12 to 512 characters.");
        hash = hasher.HashPassword(this, password);
    }

    public bool Accepts(string password) =>
        hasher.VerifyHashedPassword(this, hash, password) != PasswordVerificationResult.Failed;
}
