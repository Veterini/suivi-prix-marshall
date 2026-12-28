using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using SuiviPrix.Api;
using SuiviPrix.Shared;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

string Requis(string cle) => config[cle] is { Length: > 0 } v ? v : throw new InvalidOperationException($"Configuration manquante : {cle}");

if (Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } port) builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

// Le stockage en mémoire n'est accepté qu'en développement.
if (builder.Environment.IsDevelopment() && string.IsNullOrEmpty(config["Classeur:Id"]))
    builder.Services.AddSingleton<IClasseur, ClasseurMemoire>();
else
{
    var classeurId = Requis("Classeur:Id");
    builder.Services.AddSingleton<IClasseur>(new ClasseurGoogle(classeurId));
}

builder.Services.AddSingleton(config.GetSection("Acces").Get<OptionsAcces>() ?? new OptionsAcces());
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Depot>();
builder.Services.AddScoped<IClaimsTransformation, AjoutDuRole>();

var clientId = Requis("Google:ClientId");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    // Jeton d'identité Google : signature, émetteur, destinataire et expiration sont vérifiés.
    var autorite = config["Google:Autorite"] ?? "https://accounts.google.com";
    o.Authority = autorite;
    o.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    o.MapInboundClaims = false;
    o.TokenValidationParameters.ValidAudience = clientId;
    o.TokenValidationParameters.ValidIssuers = [autorite, autorite.Replace("https://", "")];
    o.TokenValidationParameters.NameClaimType = "email";
    o.TokenValidationParameters.RoleClaimType = AjoutDuRole.Claim;
});

builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireRole(nameof(Role.Lecteur), nameof(Role.Editeur), nameof(Role.Admin)).Build())
    .AddPolicy("Edition", p => p.RequireRole(nameof(Role.Editeur), nameof(Role.Admin)))
    .AddPolicy("Administration", p => p.RequireRole(nameof(Role.Admin)));

var origines = (config["Cors:Origines"] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(origines).AllowAnyHeader().AllowAnyMethod().SetPreflightMaxAge(TimeSpan.FromHours(1))));

var app = builder.Build();

app.UseCors();
app.UseExceptionHandler(e => e.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (statut, message) = ex switch
    {
        ErreurMetier m => (m.Statut, m.Message),
        BadHttpRequestException b => (b.StatusCode, "La demande n'est pas valide."),
        Google.GoogleApiException => (503, "La feuille de calcul est momentanément inaccessible. Réessayez dans un instant."),
        _ => (500, "Une erreur inattendue s'est produite."),
    };
    ctx.Response.StatusCode = statut;
    await ctx.Response.WriteAsJsonAsync(new Erreur(message));
}));
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => "Suivi des prix").AllowAnonymous();

var api = app.MapGroup("/api");
api.MapGet("/moi", (ClaimsPrincipal u) => new Moi(u.Email(), u.Role()));

api.MapGet("/produits", (Depot d) => d.ProduitsAsync());
api.MapGet("/produits/{id}", (string id, Depot d) => d.ProduitAsync(id));
api.MapGet("/etablissements", (Depot d) => d.EtablissementsAsync());

var edition = api.MapGroup("").RequireAuthorization("Edition");
edition.MapPost("/produits", (ProduitSaisie s, Depot d) => d.AjouterProduitAsync(s));
edition.MapPost("/etablissements", (EtablissementSaisie s, Depot d) => d.AjouterEtablissementAsync(s));
edition.MapPost("/prix", (PrixSaisie s, ClaimsPrincipal u, Depot d) => d.AjouterPrixAsync(s, u.Email()));
edition.MapDelete("/prix/{id}", (string id, ClaimsPrincipal u, Depot d) => d.SupprimerPrixAsync(id, u.Email(), u.Role()));

var admin = api.MapGroup("").RequireAuthorization("Administration");
admin.MapPut("/produits/{id}", (string id, ProduitSaisie s, Depot d) => d.ModifierProduitAsync(id, s));
admin.MapDelete("/produits/{id}", (string id, Depot d) => d.SupprimerProduitAsync(id));
admin.MapPut("/etablissements/{id}", (string id, EtablissementSaisie s, Depot d) => d.ModifierEtablissementAsync(id, s));
admin.MapDelete("/etablissements/{id}", (string id, Depot d) => d.SupprimerEtablissementAsync(id));
admin.MapGet("/acces", (Depot d) => d.AccesAsync());
admin.MapPut("/acces", (AccesSaisie s, Depot d) => d.DefinirAccesAsync(s));
admin.MapDelete("/acces/{email}", (string email, Depot d) => d.SupprimerAccesAsync(email));

app.Run();

/// <summary>Ajoute le rôle de l'utilisateur, relu à chaque requête, à partir de son adresse Google vérifiée.</summary>
public class AjoutDuRole(Depot depot) : IClaimsTransformation
{
    public const string Claim = "suivi-role";

    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        // Seule l'identité créée ici porte un rôle ; un claim du même nom dans le jeton est écarté.
        var identite = new ClaimsIdentity(principal.Identity?.AuthenticationType, "email", Claim);
        var email = principal.FindFirstValue("email");
        if (email is not null && string.Equals(principal.FindFirstValue("email_verified"), "true", StringComparison.OrdinalIgnoreCase))
        {
            email = OptionsAcces.Email(email);
            identite.AddClaim(new Claim("email", email));
            if (await depot.RoleAsync(email) is { } role) identite.AddClaim(new Claim(Claim, role.ToString()));
        }
        return new ClaimsPrincipal(identite);
    }
}

public static class Utilisateur
{
    public static string Email(this ClaimsPrincipal u) => u.FindFirstValue("email")!;
    public static Role Role(this ClaimsPrincipal u) => Enum.Parse<Role>(u.FindFirstValue(AjoutDuRole.Claim)!);
}

public partial class Program;
