using GallowsGame.Infrastructure;

namespace GallowsGame.Infrastructure;

public static class WordRules
{
    public static bool IsGuessableLetter(char c) =>
        (c >= 'A' && c <= 'Z') ||
        (c >= 'a' && c <= 'z') ||
        (c >= 'А' && c <= 'Я') ||
        (c >= 'а' && c <= 'я') ||
        c == 'Ё' || c == 'ё';

    public static string NormalizeAndValidate(string? word)
    {
        if (string.IsNullOrWhiteSpace(word))
            throw new RequestValidationException("Слово не может быть пустым.");

        if (word.Any(char.IsControl))
            throw new RequestValidationException("Слово не должно содержать управляющие символы.");

        var normalized = word.ToUpperInvariant();
        if (!normalized.Any(IsGuessableLetter))
            throw new RequestValidationException("В слове должна быть хотя бы одна русская или английская буква.");

        // Deliberately no application-level maximum length: anime titles can be long.
        return normalized;
    }
}
