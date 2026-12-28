using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using SuiviPrix.Shared;

namespace SuiviPrix.Web.Services;

public class ApiException(int statut, string message) : Exception(message)
{
    public int Statut { get; } = statut;
}

public class Api
{
    private readonly HttpClient _http;
    private readonly Session _session;

    public Api(IConfiguration config, Session session)
    {
        _http = new HttpClient { BaseAddress = new Uri(config["ApiUrl"]!.TrimEnd('/') + "/api/") };
        _session = session;
        session.ChargerMoi = () => Lire<Moi>("moi");
    }

    public Task<List<ProduitResume>> Produits() => Lire<List<ProduitResume>>("produits");
    public Task<ProduitDetail> Produit(string id) => Lire<ProduitDetail>($"produits/{Uri.EscapeDataString(id)}");
    public Task<List<Etablissement>> Etablissements() => Lire<List<Etablissement>>("etablissements");
    public Task<List<Acces>> Acces() => Lire<List<Acces>>("acces");

    public Task<Produit> AjouterProduit(ProduitSaisie s) => Envoyer<Produit>(HttpMethod.Post, "produits", s);
    public Task<Produit> ModifierProduit(string id, ProduitSaisie s) => Envoyer<Produit>(HttpMethod.Put, $"produits/{id}", s);
    public Task SupprimerProduit(string id) => Envoyer<bool>(HttpMethod.Delete, $"produits/{id}");
    public Task<Etablissement> AjouterEtablissement(EtablissementSaisie s) => Envoyer<Etablissement>(HttpMethod.Post, "etablissements", s);
    public Task<Etablissement> ModifierEtablissement(string id, EtablissementSaisie s) => Envoyer<Etablissement>(HttpMethod.Put, $"etablissements/{id}", s);
    public Task SupprimerEtablissement(string id) => Envoyer<bool>(HttpMethod.Delete, $"etablissements/{id}");
    public Task<Prix> AjouterPrix(PrixSaisie s) => Envoyer<Prix>(HttpMethod.Post, "prix", s);
    public Task SupprimerPrix(string id) => Envoyer<bool>(HttpMethod.Delete, $"prix/{id}");
    public Task<Acces> DefinirAcces(AccesSaisie s) => Envoyer<Acces>(HttpMethod.Put, "acces", s);
    public Task SupprimerAcces(string email) => Envoyer<bool>(HttpMethod.Delete, $"acces/{Uri.EscapeDataString(email)}");

    private Task<T> Lire<T>(string url) => Envoyer<T>(HttpMethod.Get, url);

    private async Task<T> Envoyer<T>(HttpMethod methode, string url, object? corps = null)
    {
        using var requete = new HttpRequestMessage(methode, url);
        requete.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _session.Jeton);
        if (corps is not null) requete.Content = JsonContent.Create(corps, corps.GetType());

        HttpResponseMessage reponse;
        try { reponse = await _http.SendAsync(requete); }
        catch (HttpRequestException) { throw new ApiException(0, "Le serveur est injoignable. Vérifiez votre connexion, puis réessayez."); }

        using (reponse)
        {
            if (reponse.IsSuccessStatusCode) return (await reponse.Content.ReadFromJsonAsync<T>())!;
            var statut = (int)reponse.StatusCode;
            if (statut == 401)
            {
                _session.Expirer();
                throw new ApiException(401, "Votre session a expiré. Reconnectez-vous, puis réessayez.");
            }
            string? message = null;
            try { message = (await reponse.Content.ReadFromJsonAsync<Erreur>())?.Message; } catch { /* réponse sans détail */ }
            throw new ApiException(statut, message ?? (statut == 403 ? "Vous n'avez pas le droit de faire cette action." : "Une erreur s'est produite. Réessayez."));
        }
    }
}
