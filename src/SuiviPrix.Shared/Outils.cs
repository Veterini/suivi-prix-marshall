using System.Globalization;
using System.Text;

namespace SuiviPrix.Shared;

public static class Outils
{
    /// <summary>Met en minuscules, retire les accents et les espaces superflus.</summary>
    public static string Normaliser(string? texte)
    {
        var sb = new StringBuilder();
        foreach (var c in (texte ?? "").Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        return string.Join(' ', sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Vrai si chaque mot recherché figure dans l'un des champs, sans tenir compte des accents ni de la casse.</summary>
    public static bool Correspond(string? recherche, params string?[] champs)
    {
        var contenu = Normaliser(string.Join(' ', champs));
        return Normaliser(recherche).Split(' ').All(contenu.Contains);
    }

    /// <summary>Dernier prix relevé dans chaque établissement, du moins cher au plus cher.</summary>
    public static List<Prix> PrixActuels(IEnumerable<Prix> prix) =>
        prix.GroupBy(p => p.EtablissementId)
            .Select(g => g.OrderBy(p => p.Date).Last()) // tri stable : à date égale, la dernière saisie l'emporte
            .OrderBy(p => p.Montant).ThenByDescending(p => p.Date)
            .ToList();
}
