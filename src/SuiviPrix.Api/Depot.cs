using System.Globalization;
using SuiviPrix.Shared;

namespace SuiviPrix.Api;

/// <summary>Erreur destinée à l'utilisateur, avec le code HTTP correspondant.</summary>
public class ErreurMetier(int statut, string message) : Exception(message)
{
    public int Statut { get; } = statut;
}

public class OptionsAcces
{
    /// <summary>Adresses toujours administratrices, séparées par « ; ».</summary>
    public string Administrateurs { get; set; } = "";
    /// <summary>Éditeurs inscrits à la création de l'onglet Acces, séparés par « ; ».</summary>
    public string EditeursInitiaux { get; set; } = "";

    public static string[] Decouper(string liste) =>
        liste.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Email).ToArray();
    public static string Email(string? email) => (email ?? "").Trim().ToLowerInvariant();
}

/// <summary>
/// Lit et écrit les données dans le classeur. Les écritures sont sérialisées : le service doit tourner
/// sur une seule instance (voir le déploiement).
/// </summary>
public class Depot(IClasseur classeur, OptionsAcces options, TimeProvider horloge)
{
    private const string Produits = "Produits", Etablissements = "Etablissements", Prix = "Prix", Acces = "Acces";
    private static readonly string[] Onglets = [Produits, Etablissements, Prix, Acces];
    private static readonly Dictionary<string, object[]> EnTetes = new()
    {
        [Produits] = ["Id", "Nom", "Marque", "Note"],
        [Etablissements] = ["Id", "Nom", "Adresse"],
        [Prix] = ["Id", "ProduitId", "EtablissementId", "Montant", "Date", "SaisiPar"],
        [Acces] = ["Email", "Role"],
    };
    private static readonly TimeSpan DureeCache = TimeSpan.FromSeconds(20);

    private readonly string[] _admins = OptionsAcces.Decouper(options.Administrateurs);
    private readonly SemaphoreSlim _verrou = new(1, 1);
    private volatile Donnees? _cache;
    private bool _initialise;

    private record Ligne<T>(int Numero, T Valeur);
    private record LignePrix(string Id, string ProduitId, string EtablissementId, decimal Montant, DateOnly Date, string SaisiPar);
    private record Donnees(DateTimeOffset LuLe, List<Ligne<Produit>> Produits, List<Ligne<Etablissement>> Etablissements,
        List<Ligne<LignePrix>> Prix, List<Ligne<Acces>> Acces);

    // ---- Lecture ----

    private async Task<Donnees> LireAsync()
    {
        if (_cache is { } c && horloge.GetUtcNow() - c.LuLe < DureeCache) return c;
        await _verrou.WaitAsync();
        try
        {
            if (_cache is { } d && horloge.GetUtcNow() - d.LuLe < DureeCache) return d;
            return await ChargerAsync();
        }
        finally { _verrou.Release(); }
    }

    private async Task<Donnees> ChargerAsync()
    {
        if (!_initialise) await classeur.CreerOngletsAsync(Onglets);
        var lu = await classeur.LireAsync(Onglets);
        if (!_initialise)
        {
            for (var i = 0; i < Onglets.Length; i++)
            {
                if (lu[i].Count > 0) continue;
                List<IList<object>> lignes = [EnTetes[Onglets[i]]];
                if (Onglets[i] == Acces)
                    lignes.AddRange(OptionsAcces.Decouper(options.EditeursInitiaux).Select(e => (IList<object>)[e, nameof(Role.Editeur)]));
                await classeur.AjouterAsync(Onglets[i], lignes);
            }
            lu = await classeur.LireAsync(Onglets);
            _initialise = true;
        }

        return _cache = new Donnees(horloge.GetUtcNow(),
            Lire(lu[0], l => Texte(l, 0) is { Length: > 0 } id
                ? new Produit(id, Texte(l, 1), Texte(l, 2), Nombre(l, 3) is { } n and >= 1 and <= 5 ? (int)n : null) : null),
            Lire(lu[1], l => Texte(l, 0) is { Length: > 0 } id ? new Etablissement(id, Texte(l, 1), Texte(l, 2)) : null),
            Lire(lu[2], l => Texte(l, 0) is { Length: > 0 } id && Nombre(l, 3) is { } m && Jour(l, 4) is { } j
                ? new LignePrix(id, Texte(l, 1), Texte(l, 2), m, j, Texte(l, 5)) : null),
            Lire(lu[3], l => OptionsAcces.Email(Texte(l, 0)) is { Length: > 0 } e
                && Enum.GetValues<Role>().Cast<Role?>().FirstOrDefault(r => Outils.Normaliser(r.ToString()) == Outils.Normaliser(Texte(l, 1))) is { } r
                ? new Acces(e, r) : null));
    }

    private static List<Ligne<T>> Lire<T>(IReadOnlyList<IList<object>> lignes, Func<IList<object>, T?> convertir) where T : class =>
        lignes.Select((l, i) => (Numero: i + 1, Valeur: i == 0 ? null : convertir(l)))
            .Where(x => x.Valeur is not null).Select(x => new Ligne<T>(x.Numero, x.Valeur!)).ToList();

    private static string Texte(IList<object> l, int i) =>
        i < l.Count ? Convert.ToString(l[i], CultureInfo.InvariantCulture)?.Trim() ?? "" : "";

    private static decimal? Nombre(IList<object> l, int i) =>
        decimal.TryParse(Texte(l, i).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Accepte 2026-12-28, 28/12/2026 et le numéro de série que Sheets donne à une date saisie à la main.</summary>
    private static DateOnly? Jour(IList<object> l, int i)
    {
        var t = Texte(l, i);
        if (DateOnly.TryParseExact(t, ["yyyy-MM-dd", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        return Nombre(l, i) is { } n and > 0 and < 2_000_000 ? new DateOnly(1899, 12, 30).AddDays((int)n) : null;
    }

    private static List<Prix> VersPrix(Donnees d, string produitId)
    {
        var noms = d.Etablissements.ToLookup(e => e.Valeur.Id, e => e.Valeur.Nom);
        return d.Prix.Select(p => p.Valeur).Where(p => p.ProduitId == produitId && noms.Contains(p.EtablissementId))
            .Select(p => new Prix(p.Id, p.ProduitId, p.EtablissementId, noms[p.EtablissementId].First(), p.Montant, p.Date, p.SaisiPar))
            .OrderBy(p => p.Date).ToList();
    }

    public async Task<Role?> RoleAsync(string email)
    {
        email = OptionsAcces.Email(email);
        if (_admins.Contains(email)) return Role.Admin;
        return (await LireAsync()).Acces.FirstOrDefault(a => a.Valeur.Email == email)?.Valeur.Role;
    }

    public async Task<List<ProduitResume>> ProduitsAsync()
    {
        var d = await LireAsync();
        return d.Produits.Select(l =>
        {
            var prix = VersPrix(d, l.Valeur.Id);
            var actuels = Outils.PrixActuels(prix);
            return new ProduitResume(l.Valeur, actuels.FirstOrDefault()?.Montant, actuels.FirstOrDefault()?.Etablissement,
                actuels.Count, prix.LastOrDefault()?.Date);
        }).OrderBy(p => Outils.Normaliser(p.Produit.Nom)).ToList();
    }

    public async Task<ProduitDetail> ProduitAsync(string id)
    {
        var d = await LireAsync();
        return new ProduitDetail(Trouver(d.Produits, p => p.Id == id, "Ce produit n'existe pas.").Valeur, VersPrix(d, id));
    }

    public async Task<List<Etablissement>> EtablissementsAsync() =>
        (await LireAsync()).Etablissements.Select(e => e.Valeur).OrderBy(e => Outils.Normaliser(e.Nom)).ToList();

    public async Task<List<Acces>> AccesAsync() =>
        _admins.Select(a => new Acces(a, Role.Admin, true))
            .Concat((await LireAsync()).Acces.Select(a => a.Valeur).Where(a => !_admins.Contains(a.Email))).ToList();

    // ---- Écriture ----

    /// <summary>Relit le classeur avant d'écrire, pour que les numéros de ligne soient à jour.</summary>
    private async Task<T> EcrireAsync<T>(Func<Donnees, Task<T>> action)
    {
        await _verrou.WaitAsync();
        try { return await action(await ChargerAsync()); }
        finally { _cache = null; _verrou.Release(); }
    }

    public Task<Produit> AjouterProduitAsync(ProduitSaisie s) => EcrireAsync(async d =>
    {
        var p = Valider(d, s, NouvelId());
        await classeur.AjouterAsync(Produits, [VersLigne(p)]);
        return p;
    });

    public Task<Produit> ModifierProduitAsync(string id, ProduitSaisie s) => EcrireAsync(async d =>
    {
        var ligne = Trouver(d.Produits, p => p.Id == id, "Ce produit n'existe pas.");
        var p = Valider(d, s, id);
        await classeur.ModifierAsync(Produits, ligne.Numero, VersLigne(p));
        return p;
    });

    public Task<bool> SupprimerProduitAsync(string id) => EcrireAsync(async d =>
    {
        var ligne = Trouver(d.Produits, p => p.Id == id, "Ce produit n'existe pas.");
        await classeur.SupprimerAsync([(Produits, ligne.Numero), .. d.Prix.Where(p => p.Valeur.ProduitId == id).Select(p => (Prix, p.Numero))]);
        return true;
    });

    public Task<Etablissement> AjouterEtablissementAsync(EtablissementSaisie s) => EcrireAsync(async d =>
    {
        var e = Valider(d, s, NouvelId());
        await classeur.AjouterAsync(Etablissements, [VersLigne(e)]);
        return e;
    });

    public Task<Etablissement> ModifierEtablissementAsync(string id, EtablissementSaisie s) => EcrireAsync(async d =>
    {
        var ligne = Trouver(d.Etablissements, e => e.Id == id, "Cet établissement n'existe pas.");
        var e = Valider(d, s, id);
        await classeur.ModifierAsync(Etablissements, ligne.Numero, VersLigne(e));
        return e;
    });

    public Task<bool> SupprimerEtablissementAsync(string id) => EcrireAsync(async d =>
    {
        var ligne = Trouver(d.Etablissements, e => e.Id == id, "Cet établissement n'existe pas.");
        await classeur.SupprimerAsync([(Etablissements, ligne.Numero), .. d.Prix.Where(p => p.Valeur.EtablissementId == id).Select(p => (Prix, p.Numero))]);
        return true;
    });

    public Task<Prix> AjouterPrixAsync(PrixSaisie s, string email) => EcrireAsync(async d =>
    {
        Trouver(d.Produits, p => p.Id == s.ProduitId, "Ce produit n'existe pas.");
        var e = Trouver(d.Etablissements, e => e.Id == s.EtablissementId, "Cet établissement n'existe pas.").Valeur;
        var montant = Math.Round(s.Montant, 2, MidpointRounding.AwayFromZero);
        Exiger(montant is > 0 and <= 1_000_000, "Le prix doit être supérieur à 0 et inférieur à 1 000 000.");
        // Marge de 14 h : la date locale de l'utilisateur peut être en avance sur l'heure UTC du serveur.
        Exiger(s.Date <= DateOnly.FromDateTime(horloge.GetUtcNow().UtcDateTime.AddHours(14)), "La date ne peut pas être dans le futur.");
        Exiger(s.Date.Year >= 2000, "La date est trop ancienne.");
        var p = new Prix(NouvelId(), s.ProduitId, e.Id, e.Nom, montant, s.Date, email);
        await classeur.AjouterAsync(Prix, [[p.Id, p.ProduitId, p.EtablissementId, p.Montant, p.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), email]]);
        return p;
    });

    /// <summary>Un éditeur ne peut retirer que ses propres saisies.</summary>
    public Task<bool> SupprimerPrixAsync(string id, string email, Role role) => EcrireAsync(async d =>
    {
        var ligne = Trouver(d.Prix, p => p.Id == id, "Ce prix n'existe pas.");
        if (role != Role.Admin && OptionsAcces.Email(ligne.Valeur.SaisiPar) != email)
            throw new ErreurMetier(403, "Vous ne pouvez supprimer que les prix que vous avez saisis.");
        await classeur.SupprimerAsync([(Prix, ligne.Numero)]);
        return true;
    });

    public Task<Acces> DefinirAccesAsync(AccesSaisie s) => EcrireAsync(async d =>
    {
        var email = OptionsAcces.Email(s.Email);
        Exiger(email.Length is > 0 and <= 200 && System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^@\s;]+@[^@\s;]+\.[^@\s;]+$"), "L'adresse mail n'est pas valide.");
        Exiger(Enum.IsDefined(s.Role), "Le rôle n'est pas valide.");
        VerifierNonProtege(email);
        IList<object> valeurs = [email, s.Role.ToString()];
        if (d.Acces.FirstOrDefault(a => a.Valeur.Email == email) is { } ligne) await classeur.ModifierAsync(Acces, ligne.Numero, valeurs);
        else await classeur.AjouterAsync(Acces, [valeurs]);
        return new Acces(email, s.Role);
    });

    public Task<bool> SupprimerAccesAsync(string adresse) => EcrireAsync(async d =>
    {
        var email = OptionsAcces.Email(adresse);
        VerifierNonProtege(email);
        Trouver(d.Acces, a => a.Email == email, "Cette adresse n'a pas d'accès.");
        await classeur.SupprimerAsync(d.Acces.Where(a => a.Valeur.Email == email).Select(a => (Acces, a.Numero)).ToList());
        return true;
    });

    // ---- Validation ----

    private void VerifierNonProtege(string email) =>
        Exiger(!_admins.Contains(email), "Cet administrateur est défini dans la configuration du serveur et ne peut pas être modifié ici.");

    private static Produit Valider(Donnees d, ProduitSaisie s, string id)
    {
        var p = new Produit(id, Champ(s.Nom, "Le nom", 100, true), Champ(s.Marque, "La marque", 100, false), s.Note);
        Exiger(p.Note is null or (>= 1 and <= 5), "La note doit être comprise entre 1 et 5.");
        if (d.Produits.Any(x => x.Valeur.Id != id && Outils.Normaliser(x.Valeur.Nom) == Outils.Normaliser(p.Nom) && Outils.Normaliser(x.Valeur.Marque) == Outils.Normaliser(p.Marque)))
            throw new ErreurMetier(409, "Un produit avec ce nom et cette marque existe déjà.");
        return p;
    }

    private static Etablissement Valider(Donnees d, EtablissementSaisie s, string id)
    {
        var e = new Etablissement(id, Champ(s.Nom, "Le nom", 100, true), Champ(s.Adresse, "L'adresse", 250, false));
        if (d.Etablissements.Any(x => x.Valeur.Id != id && Outils.Normaliser(x.Valeur.Nom) == Outils.Normaliser(e.Nom) && Outils.Normaliser(x.Valeur.Adresse) == Outils.Normaliser(e.Adresse)))
            throw new ErreurMetier(409, "Un établissement avec ce nom et cette adresse existe déjà.");
        return e;
    }

    private static string Champ(string? valeur, string libelle, int max, bool obligatoire)
    {
        var v = (valeur ?? "").Trim();
        Exiger(!obligatoire || v.Length > 0, $"{libelle} est obligatoire.");
        Exiger(v.Length <= max, $"{libelle} ne peut pas dépasser {max} caractères.");
        return v;
    }

    private static void Exiger(bool condition, string message)
    {
        if (!condition) throw new ErreurMetier(400, message);
    }

    private static Ligne<T> Trouver<T>(List<Ligne<T>> lignes, Func<T, bool> critere, string message) =>
        lignes.FirstOrDefault(l => critere(l.Valeur)) ?? throw new ErreurMetier(404, message);

    private static string NouvelId() => Guid.NewGuid().ToString("N")[..12];
    private static IList<object> VersLigne(Produit p) => [p.Id, p.Nom, p.Marque, p.Note?.ToString(CultureInfo.InvariantCulture) ?? ""];
    private static IList<object> VersLigne(Etablissement e) => [e.Id, e.Nom, e.Adresse];
}
