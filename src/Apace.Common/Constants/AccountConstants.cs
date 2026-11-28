using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Apace.Common.Constants;

public static partial class AccountConstants
{
    // Str - for some reason string interpolation with string constants works, but it does not work with int, so need to have string variants for usage in attributes
    public const int UsernameLengthMin = 3;
    public const string UsernameLengthMinStr = "3";
    public const int UsernameLengthMax = 16; // keep in sync with Apace.ApiServer.Controllers.Live.LoginController.GenerateUserId()
    public const string UsernameLengthMaxStr = "16";

    public const int PasswordLengthMin = 4;
    public const string PasswordLengthMinStr = "4";
    public const int PasswordLengthMax = 32;
    public const string PasswordLengthMaxStr = "32";

    public const int NameLengthMin = 2;
    public const int NameLengthMax = 100;

    public static bool TryNormalizeName(string? input, out string? name, out string? error)
    {
        name = null;
        error = null;
        string trimmed = input?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (trimmed.Length < NameLengthMin || trimmed.Length > NameLengthMax)
        {
            error = $"Display name must be {NameLengthMin}-{NameLengthMax} characters long";
            return false;
        }

        name = trimmed;
        return true;
    }

    public const string UsernameAllowedCharacters = "letters (upper and lower case), numbers, spaces, underscores and dashes";

    // Applied to the trimmed username, only on registration; login resolves usernames case-insensitively
    // (SQLite COLLATE NOCASE) so existing accounts keep working with any casing the user types.
    // keep in sync with Apace.ApiServer.Controllers.Live.LoginController.Register()
    [GeneratedRegex("^[A-Za-z0-9 _-]+$", RegexOptions.CultureInvariant)]
    public static partial Regex GetUsernameRegex();

    public static byte[] HashPassword(string password, byte[] salt)
    {
        Debug.Assert(password.Length <= PasswordLengthMax);

        byte[] passwordUTF8 = Encoding.UTF8.GetBytes(password);

        return Org.BouncyCastle.Crypto.Generators.SCrypt.Generate(passwordUTF8, salt, 16384, 8, 1, 64);
    }
}
