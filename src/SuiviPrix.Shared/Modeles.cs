using System.Text.Json.Serialization;

namespace SuiviPrix.Shared;

[JsonConverter(typeof(JsonStringEnumConverter<Role>))]
public enum Role { Lecteur = 1, Editeur = 2, Admin = 3 }

public record Moi(string Email, Role Role);

public record Produit(string Id, string Nom, string Marque, int? Note);
public record ProduitSaisie(string Nom, string Marque, int? Note);

public record ProduitResume(Produit Produit, decimal? MeilleurPrix, string? MeilleurEtablissement, int NbEtablissements, DateOnly? DernierReleve);
public record ProduitDetail(Produit Produit, List<Prix> Prix);

public record Etablissement(string Id, string Nom, string Adresse);
public record EtablissementSaisie(string Nom, string Adresse);

public record Prix(string Id, string ProduitId, string EtablissementId, string Etablissement, decimal Montant, DateOnly Date, string SaisiPar);
public record PrixSaisie(string ProduitId, string EtablissementId, decimal Montant, DateOnly Date);

/// <param name="Protege">Administrateur défini dans la configuration du serveur : ni modifiable, ni supprimable.</param>
public record Acces(string Email, Role Role, bool Protege = false);
public record AccesSaisie(string Email, Role Role);

public record Erreur(string Message);
