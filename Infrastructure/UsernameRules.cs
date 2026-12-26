using System.Text.RegularExpressions;

namespace GallowsGame.Infrastructure;

public static class UsernameRules
{
    private static readonly Regex AllowedCharacters = new(
        @"^(?=.*[\p{L}\p{N}])[\p{L}\p{M}\p{N}._-]+$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static string NormalizeAndValidate(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !AllowedCharacters.IsMatch(name))
            throw new RequestValidationException("Имя пользователя может содержать буквы любых алфавитов, цифры и символы . _ -; пробелы и эмодзи не допускаются.");

        return name.ToUpperInvariant();
    }
}
