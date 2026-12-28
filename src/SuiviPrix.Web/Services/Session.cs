using Microsoft.Extensions.Configuration;
using Microsoft.JSInterop;
using SuiviPrix.Shared;

namespace SuiviPrix.Web.Services;

public enum EtatSession { Chargement, Deconnecte, Connecte, Expiree }

/// <summary>Connexion Google : garde le jeton d'identité le temps de l'onglet et connaît le rôle de l'utilisateur.</summary>
public sealed class Session(IJSRuntime js, IConfiguration config) : IDisposable
{
    private DotNetObjectReference<Session>? _ref;

    public string? Jeton { get; private set; }
    public Moi? Moi { get; private set; }
    public string? Message { get; private set; }
    public EtatSession Etat { get; private set; }
    public bool PeutEditer => Moi?.Role >= Role.Editeur;
    public bool EstAdmin => Moi?.Role == Role.Admin;

    public event Action? Change;
    /// <summary>Demande le rôle au serveur ; renseigné par <see cref="Api"/>.</summary>
    public Func<Task<Moi>>? ChargerMoi { get; set; }

    public async Task DemarrerAsync()
    {
        _ref = DotNetObjectReference.Create(this);
        var jeton = await js.InvokeAsync<string?>("suivi.jeton");
        if (jeton is not null) await RecevoirJeton(jeton);
        else Passer(EtatSession.Deconnecte);
    }

    public ValueTask AfficherBoutonAsync(string id) =>
        js.InvokeVoidAsync("suivi.afficherBouton", config["GoogleClientId"], id, _ref);

    [JSInvokable]
    public async Task RecevoirJeton(string jeton)
    {
        Jeton = jeton;
        Message = null;
        try
        {
            Moi = await ChargerMoi!();
            await js.InvokeVoidAsync("suivi.garderJeton", jeton);
            Passer(EtatSession.Connecte);
        }
        catch (ApiException e)
        {
            await DeconnecterAsync();
            Message = e.Statut switch
            {
                403 => "Ce compte Google n'est pas autorisé à utiliser l'application. Demandez un accès à l'administrateur.",
                401 => null,
                _ => e.Message,
            };
            Change?.Invoke();
        }
    }

    /// <summary>Le jeton Google dure une heure. La page en cours reste affichée pour ne pas perdre une saisie.</summary>
    public void Expirer()
    {
        if (Etat == EtatSession.Connecte) Passer(EtatSession.Expiree);
    }

    public async Task DeconnecterAsync()
    {
        Jeton = null;
        Moi = null;
        await js.InvokeVoidAsync("suivi.oublier");
        Passer(EtatSession.Deconnecte);
    }

    private void Passer(EtatSession etat)
    {
        Etat = etat;
        Change?.Invoke();
    }

    public void Dispose() => _ref?.Dispose();
}
