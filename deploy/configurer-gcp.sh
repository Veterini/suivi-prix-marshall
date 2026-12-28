#!/usr/bin/env bash
# Prépare Google Cloud pour l'application. À lancer une fois dans Cloud Shell ; peut être relancé sans risque.
# Usage : deploy/configurer-gcp.sh <identifiant du projet Google Cloud>
set -euo pipefail

projet=${1:?Usage : deploy/configurer-gcp.sh <identifiant du projet>}
depot=1515752996 # numéro de Veterini/suivi-prix-marshall ; contrairement au nom, il ne peut pas être repris par un autre
region=europe-west1
api="suivi-prix-api@$projet.iam.gserviceaccount.com"
deploiement="deploiement@$projet.iam.gserviceaccount.com"
g() { gcloud --project "$projet" --quiet "$@"; }
# Un compte de service tout juste créé met quelques secondes à être reconnu.
insister() { for _ in 1 2 3 4 5 6; do "$@" >/dev/null && return; sleep 10; done; return 1; }

echo "1/4 Activation des services"
g services enable cloudresourcemanager.googleapis.com run.googleapis.com artifactregistry.googleapis.com sheets.googleapis.com \
  iam.googleapis.com iamcredentials.googleapis.com sts.googleapis.com

numero=$(g projects describe "$projet" --format='value(projectNumber)')

echo "2/4 Dépôt d'images"
g artifacts repositories describe suivi-prix --location "$region" >/dev/null 2>&1 ||
  g artifacts repositories create suivi-prix --location "$region" --repository-format docker
regles=$(mktemp)
cat > "$regles" <<'JSON'
[{"name":"garder-3","action":{"type":"Keep"},"mostRecentVersions":{"keepCount":3}},
 {"name":"supprimer-anciennes","action":{"type":"Delete"},"condition":{"tagState":"any","olderThan":"1d"}}]
JSON
g artifacts repositories set-cleanup-policies suivi-prix --location "$region" --policy "$regles" --no-dry-run >/dev/null

echo "3/4 Comptes de service"
for compte in suivi-prix-api deploiement; do
  g iam service-accounts describe "$compte@$projet.iam.gserviceaccount.com" >/dev/null 2>&1 ||
    g iam service-accounts create "$compte"
done
insister g projects add-iam-policy-binding "$projet" --member "serviceAccount:$deploiement" --role roles/run.admin --condition None
insister g artifacts repositories add-iam-policy-binding suivi-prix --location "$region" \
  --member "serviceAccount:$deploiement" --role roles/artifactregistry.writer
insister g iam service-accounts add-iam-policy-binding "$api" \
  --member "serviceAccount:$deploiement" --role roles/iam.serviceAccountUser

echo "4/4 Autorisation du dépôt GitHub, sans clé à stocker"
g iam workload-identity-pools describe github --location global >/dev/null 2>&1 ||
  g iam workload-identity-pools create github --location global
g iam workload-identity-pools providers describe depot --location global --workload-identity-pool github >/dev/null 2>&1 ||
  g iam workload-identity-pools providers create-oidc depot --location global --workload-identity-pool github \
    --issuer-uri https://token.actions.githubusercontent.com \
    --attribute-mapping 'google.subject=assertion.sub,attribute.repository_id=assertion.repository_id' \
    --attribute-condition "assertion.repository_id == '$depot' && assertion.ref == 'refs/heads/main'"
insister g iam service-accounts add-iam-policy-binding "$deploiement" --role roles/iam.workloadIdentityUser \
  --member "principalSet://iam.googleapis.com/projects/$numero/locations/global/workloadIdentityPools/github/attribute.repository_id/$depot"

cat <<FIN

Terminé.
  GCP_PROJET = $projet
  GCP_NUMERO = $numero

Partagez maintenant la feuille de calcul, en « Éditeur », avec :
  $api
FIN
