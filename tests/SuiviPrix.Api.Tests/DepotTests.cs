using SuiviPrix.Shared;

namespace SuiviPrix.Api.Tests;

public class DepotTests
{
    private readonly ClasseurMemoire _classeur = new();
    private readonly Depot _depot;
    private static readonly DateOnly Jour = new(2026, 1, 10);

    public DepotTests() => _depot = Creer();

    private Depot Creer() => new(_classeur, new OptionsAcces { Administrateurs = "Admin@test.fr", EditeursInitiaux = "a@test.fr; b@test.fr" }, TimeProvider.System);

    [Fact]
    public async Task Initialise_les_onglets_une_seule_fois()
    {
        Assert.Equal(Role.Admin, await _depot.RoleAsync("admin@TEST.fr"));
        Assert.Equal(Role.Editeur, await _depot.RoleAsync("a@test.fr"));
        Assert.Null(await _depot.RoleAsync("inconnu@test.fr"));

        await _depot.SupprimerAccesAsync("a@test.fr");
        Assert.Null(await Creer().RoleAsync("a@test.fr")); // un redémarrage ne rétablit pas l'accès retiré
        Assert.Equal(2, _classeur.Onglets["Acces"].Count);
    }

    [Fact]
    public async Task Le_meilleur_prix_est_le_moins_cher_des_prix_actuels()
    {
        var p = await _depot.AjouterProduitAsync(new("Café", "Zed", 4));
        var e1 = await _depot.AjouterEtablissementAsync(new("Un", ""));
        var e2 = await _depot.AjouterEtablissementAsync(new("Deux", ""));
        await _depot.AjouterPrixAsync(new(p.Id, e1.Id, 1m, Jour), "a@test.fr");
        await _depot.AjouterPrixAsync(new(p.Id, e1.Id, 5m, Jour.AddDays(5)), "a@test.fr");
        await _depot.AjouterPrixAsync(new(p.Id, e2.Id, 3.456m, Jour), "a@test.fr");

        var r = Assert.Single(await _depot.ProduitsAsync());
        Assert.Equal((3.46m, "Deux", 2, Jour.AddDays(5)), (r.MeilleurPrix, r.MeilleurEtablissement, r.NbEtablissements, r.DernierReleve));
    }

    [Fact]
    public async Task Supprimer_un_etablissement_retire_ses_prix_et_pas_les_autres()
    {
        var p = await _depot.AjouterProduitAsync(new("Thé", "", null));
        var e1 = await _depot.AjouterEtablissementAsync(new("Un", ""));
        var e2 = await _depot.AjouterEtablissementAsync(new("Deux", ""));
        foreach (var (e, m) in new[] { (e1, 1m), (e2, 2m), (e1, 3m), (e2, 4m) })
            await _depot.AjouterPrixAsync(new(p.Id, e.Id, m, Jour), "a@test.fr");

        await _depot.SupprimerEtablissementAsync(e1.Id);

        Assert.Equal([2m, 4m], (await _depot.ProduitAsync(p.Id)).Prix.Select(x => x.Montant));
        Assert.Equal(3, _classeur.Onglets["Prix"].Count);
        Assert.Equal("Deux", Assert.Single(await _depot.EtablissementsAsync()).Nom);
    }

    [Fact]
    public async Task Refuse_les_saisies_invalides()
    {
        var p = await _depot.AjouterProduitAsync(new("Pâtes", "Rio", null));
        var e = await _depot.AjouterEtablissementAsync(new("Un", ""));
        async Task Refuse(int statut, Func<Task> f) => Assert.Equal(statut, (await Assert.ThrowsAsync<ErreurMetier>(f)).Statut);

        await Refuse(409, () => _depot.AjouterProduitAsync(new(" pates", "RIO", null)));
        await Refuse(400, () => _depot.AjouterProduitAsync(new(" ", "", null)));
        await Refuse(400, () => _depot.AjouterProduitAsync(new("X", "", 6)));
        await Refuse(400, () => _depot.AjouterPrixAsync(new(p.Id, e.Id, 0, Jour), "a@test.fr"));
        await Refuse(400, () => _depot.AjouterPrixAsync(new(p.Id, e.Id, 1, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3)), "a@test.fr"));
        await Refuse(404, () => _depot.AjouterPrixAsync(new("absent", e.Id, 1, Jour), "a@test.fr"));
        await Refuse(400, () => _depot.DefinirAccesAsync(new("admin@test.fr", Role.Lecteur)));
        await Refuse(400, () => _depot.SupprimerAccesAsync("admin@test.fr"));
        await Refuse(400, () => _depot.DefinirAccesAsync(new("pas-un-mail", Role.Lecteur)));
    }

    [Fact]
    public async Task Lit_les_lignes_modifiees_a_la_main()
    {
        await _depot.ProduitsAsync();
        _classeur.Onglets["Produits"].Add(["p1", "Riz", "", 3L]);
        _classeur.Onglets["Produits"].Add([]);
        _classeur.Onglets["Etablissements"].Add(["e1", "Un"]);
        _classeur.Onglets["Prix"].Add(["x1", "p1", "e1", 2.5, 46032L]); // numéro de série Sheets du 10/01/2026
        _classeur.Onglets["Prix"].Add(["x2", "p1", "e1", "2,75", "11/01/2026"]);
        _classeur.Onglets["Prix"].Add(["x3", "p1", "e1", "abc", "11/01/2026"]);

        var prix = (await Creer().ProduitAsync("p1")).Prix;
        Assert.Equal([(2.5m, Jour), (2.75m, Jour.AddDays(1))], prix.Select(x => (x.Montant, x.Date)));
    }

    [Theory]
    [InlineData("cafe zed", true)]
    [InlineData("ZÉD", true)]
    [InlineData("", true)]
    [InlineData("the", false)]
    public void Recherche_sans_accents(string recherche, bool attendu) =>
        Assert.Equal(attendu, Outils.Correspond(recherche, "Café moulu", "Zed"));
}
