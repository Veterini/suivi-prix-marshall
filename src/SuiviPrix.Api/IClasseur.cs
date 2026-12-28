namespace SuiviPrix.Api;

/// <summary>Accès brut aux onglets de la feuille de calcul. Les numéros de ligne commencent à 1, l'en-tête étant la ligne 1.</summary>
public interface IClasseur
{
    /// <summary>Crée les onglets absents. Un onglet déjà présent n'est pas touché.</summary>
    Task CreerOngletsAsync(IReadOnlyCollection<string> onglets);
    Task<IReadOnlyList<IReadOnlyList<IList<object>>>> LireAsync(IReadOnlyList<string> onglets);
    Task AjouterAsync(string onglet, IList<IList<object>> lignes);
    Task ModifierAsync(string onglet, int ligne, IList<object> valeurs);
    /// <summary>Supprime toutes les lignes en une seule opération.</summary>
    Task SupprimerAsync(IReadOnlyCollection<(string Onglet, int Ligne)> lignes);
}

/// <summary>Classeur en mémoire, pour le développement et les tests.</summary>
public class ClasseurMemoire : IClasseur
{
    public Dictionary<string, List<IList<object>>> Onglets { get; } = [];

    public Task CreerOngletsAsync(IReadOnlyCollection<string> onglets)
    {
        foreach (var o in onglets) Onglets.TryAdd(o, []);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<IReadOnlyList<IList<object>>>> LireAsync(IReadOnlyList<string> onglets) =>
        Task.FromResult<IReadOnlyList<IReadOnlyList<IList<object>>>>(
            onglets.Select(o => (IReadOnlyList<IList<object>>)Onglets[o].ToList()).ToList());

    public Task AjouterAsync(string onglet, IList<IList<object>> lignes)
    {
        Onglets[onglet].AddRange(lignes);
        return Task.CompletedTask;
    }

    public Task ModifierAsync(string onglet, int ligne, IList<object> valeurs)
    {
        Onglets[onglet][ligne - 1] = valeurs;
        return Task.CompletedTask;
    }

    public Task SupprimerAsync(IReadOnlyCollection<(string Onglet, int Ligne)> lignes)
    {
        foreach (var (o, l) in lignes.OrderByDescending(x => x.Ligne)) Onglets[o].RemoveAt(l - 1);
        return Task.CompletedTask;
    }
}
