# Suivi des prix

Application familiale pour suivre le prix de produits dans différents établissements.

- **Site** : Blazor WebAssembly (.NET 10), hébergé sur GitHub Pages.
- **API** : ASP.NET Core (.NET 10), hébergée sur Google Cloud Run. Elle vérifie la connexion Google et le droit de l'utilisateur à chaque demande.
- **Données** : une feuille Google Sheets. L'API y crée les onglets `Produits`, `Etablissements`, `Prix` et `Acces` à la première connexion, et ne touche pas aux autres.

| Droit | Consulter | Enregistrer produits, établissements et prix | Administration |
|---|---|---|---|
| Lecteur | oui | | |
| Éditeur | oui | oui, et supprimer ses propres prix | |
| Administrateur | oui | oui | oui |

Les accès se gèrent dans la page Administration. L'administrateur défini dans la configuration garde toujours son accès.

## Mise en service

1. **Projet Google Cloud.** Créez un projet dans la [console](https://console.cloud.google.com/projectcreate) et associez-lui un [compte de facturation](https://console.cloud.google.com/billing/projects). Cloud Run l'exige, même pour un usage qui reste dans l'offre gratuite.
2. **Préparation.** Dans [Cloud Shell](https://shell.cloud.google.com), lancez :
   ```bash
   git clone https://github.com/Veterini/suivi-prix-marshall && cd suivi-prix-marshall
   deploy/configurer-gcp.sh IDENTIFIANT_DU_PROJET
   ```
3. **Feuille de calcul.** Partagez-la en « Éditeur » avec l'adresse `suivi-prix-api@…` affichée à la fin du script. C'est l'identité de l'API, sans mot de passe ni clé.
4. **Connexion Google.** Dans [Google Auth Platform](https://console.cloud.google.com/auth/overview), configurez l'application en type « Externe », puis publiez-la (rubrique Audience). Créez ensuite un [client](https://console.cloud.google.com/auth/clients) de type « Application Web » avec l'origine JavaScript autorisée `https://veterini.github.io`.
5. **Réglages GitHub.** Dans Settings > Secrets and variables > Actions, renseignez :

   | Type | Nom | Valeur |
   |---|---|---|
   | Variable | `GCP_PROJET` | identifiant du projet |
   | Variable | `GCP_NUMERO` | numéro du projet |
   | Variable | `GOOGLE_CLIENT_ID` | identifiant du client créé à l'étape 4 |
   | Secret | `CLASSEUR_ID` | identifiant de la feuille, pris dans son adresse |
   | Secret | `ADMINISTRATEURS` | adresses séparées par `;` |
   | Secret | `EDITEURS_INITIAUX` | adresses séparées par `;`, inscrites à la création de l'onglet `Acces` |

   Dans Settings > Pages, choisissez la source « GitHub Actions ».
6. **Déploiement.** Lancez le workflow « Tests et déploiement » depuis l'onglet Actions. Il se relance ensuite à chaque modification de `main`.

Le dépôt est public : n'y écrivez ni adresse mail, ni identifiant de la feuille.

## Développement

```bash
# API avec des données en mémoire, perdues à l'arrêt
Google__ClientId=VOTRE_CLIENT_ID Acces__Administrateurs=vous@exemple.fr Cors__Origines=http://localhost:5200 dotnet run --project src/SuiviPrix.Api
# Site (renseignez GoogleClientId dans src/SuiviPrix.Web/wwwroot/appsettings.json)
dotnet run --project src/SuiviPrix.Web
# Tests
dotnet test tests/SuiviPrix.Api.Tests
```

Le client Google doit aussi autoriser les origines `http://localhost` et `http://localhost:5200`.
