using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using SuiviPrix.Shared;

namespace SuiviPrix.Api.Tests;

public class Fabrique : WebApplicationFactory<Program>
{
    public static readonly RsaSecurityKey Cle = new(System.Security.Cryptography.RSA.Create(2048)) { KeyId = "test" };

    protected override void ConfigureWebHost(IWebHostBuilder b)
    {
        b.UseSetting("environment", "Development");
        b.UseSetting("Google:ClientId", "client-test");
        b.UseSetting("Acces:Administrateurs", "admin@test.fr");
        b.UseSetting("Acces:EditeursInitiaux", "editeur@test.fr");
        b.UseSetting("Cors:Origines", "https://site.test");
        b.ConfigureTestServices(s => s.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            var c = new OpenIdConnectConfiguration { Issuer = "https://accounts.google.com" };
            c.SigningKeys.Add(Cle);
            o.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(c);
        }));
    }

    public HttpClient Client(string email, string audience = "client-test", string emetteur = "https://accounts.google.com",
        bool verifie = true, int minutes = 60, SecurityKey? cle = null, Dictionary<string, object>? plus = null)
    {
        var claims = new Dictionary<string, object>(plus ?? []) { ["email"] = email, ["email_verified"] = verifie };
        var jeton = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = emetteur, Audience = audience, Claims = claims,
            NotBefore = DateTime.UtcNow.AddHours(-2), IssuedAt = DateTime.UtcNow.AddHours(-2), Expires = DateTime.UtcNow.AddMinutes(minutes),
            SigningCredentials = new SigningCredentials(cle ?? Cle, SecurityAlgorithms.RsaSha256),
        });
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jeton);
        return client;
    }
}

public class SecuriteTests(Fabrique f) : IClassFixture<Fabrique>
{
    private static async Task<HttpStatusCode> Moi(HttpClient c) => (await c.GetAsync("/api/moi")).StatusCode;

    [Fact]
    public async Task Refuse_les_jetons_invalides()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await Moi(f.CreateClient()));
        Assert.Equal(HttpStatusCode.Unauthorized, await Moi(f.Client("admin@test.fr", audience: "autre")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Moi(f.Client("admin@test.fr", emetteur: "https://mechant.test")));
        Assert.Equal(HttpStatusCode.Unauthorized, await Moi(f.Client("admin@test.fr", minutes: -30)));
        Assert.Equal(HttpStatusCode.Unauthorized, await Moi(f.Client("admin@test.fr", cle: new RsaSecurityKey(System.Security.Cryptography.RSA.Create(2048)) { KeyId = "test" })));
    }

    [Fact]
    public async Task Refuse_les_comptes_non_autorises()
    {
        Assert.Equal(HttpStatusCode.Forbidden, await Moi(f.Client("inconnu@test.fr")));
        Assert.Equal(HttpStatusCode.Forbidden, await Moi(f.Client("admin@test.fr", verifie: false)));
        Assert.Equal(HttpStatusCode.Forbidden, await Moi(f.Client("inconnu@test.fr", plus: new() { ["suivi-role"] = "Admin" })));
    }

    [Fact]
    public async Task Accepte_les_deux_formes_d_emetteur_google() =>
        Assert.Equal(HttpStatusCode.OK, await Moi(f.Client("admin@test.fr", emetteur: "accounts.google.com")));

    [Fact]
    public async Task Applique_les_roles()
    {
        var admin = f.Client("admin@test.fr");
        var editeur = f.Client("editeur@test.fr");
        await admin.PutAsJsonAsync("/api/acces", new AccesSaisie("lecteur@test.fr", Role.Lecteur));
        var lecteur = f.Client("lecteur@test.fr");

        Assert.Equal(HttpStatusCode.OK, (await lecteur.GetAsync("/api/produits")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lecteur.PostAsJsonAsync("/api/produits", new ProduitSaisie("A", "", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editeur.GetAsync("/api/acces")).StatusCode);

        var p = (await (await editeur.PostAsJsonAsync("/api/produits", new ProduitSaisie("A", "", null))).Content.ReadFromJsonAsync<Produit>())!;
        Assert.Equal(HttpStatusCode.Forbidden, (await editeur.DeleteAsync($"/api/produits/{p.Id}")).StatusCode);
        var e = (await (await editeur.PostAsJsonAsync("/api/etablissements", new EtablissementSaisie("E", ""))).Content.ReadFromJsonAsync<Etablissement>())!;

        async Task<Prix> Ajouter(HttpClient c) => (await (await c.PostAsJsonAsync("/api/prix",
            new PrixSaisie(p.Id, e.Id, 2, new DateOnly(2026, 1, 1)))).Content.ReadFromJsonAsync<Prix>())!;
        Assert.Equal(HttpStatusCode.Forbidden, (await editeur.DeleteAsync($"/api/prix/{(await Ajouter(admin)).Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await editeur.DeleteAsync($"/api/prix/{(await Ajouter(editeur)).Id}")).StatusCode);

        var doublon = await admin.PostAsJsonAsync("/api/produits", new ProduitSaisie("a", "", null));
        Assert.Equal(HttpStatusCode.Conflict, doublon.StatusCode);
        Assert.Contains("existe déjà", (await doublon.Content.ReadFromJsonAsync<Erreur>())!.Message);

        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync("/api/acces/lecteur@test.fr")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lecteur.GetAsync("/api/produits")).StatusCode);
    }

    [Fact]
    public async Task Cors_present_meme_sur_une_erreur()
    {
        var c = f.Client("admin@test.fr");
        c.DefaultRequestHeaders.Add("Origin", "https://site.test");
        var r = await c.GetAsync("/api/produits/absent");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("https://site.test", r.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }
}
