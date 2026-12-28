#!/usr/bin/env bash
# Prépare le site pour GitHub Pages dans ./publication/wwwroot.
# Usage : deploy/publier-site.sh <chemin de base> <adresse de l'API> <identifiant client Google>
set -euo pipefail
cd "$(dirname "$0")/.."
base=$1 api=$2 client=$3

rm -rf publication
dotnet publish src/SuiviPrix.Web -c Release -o publication
cd publication/wwwroot

# Le site est servi sous /nom-du-depot/ et non à la racine.
sed -i "s#<base href=\"/\" />#<base href=\"$base\" />#" index.html
grep -q "<base href=\"$base\" />" index.html
printf '{ "ApiUrl": "%s", "GoogleClientId": "%s" }\n' "$api" "$client" > appsettings.json
# Versions compressées devenues fausses après ces deux modifications.
rm -f index.html.* appsettings.json.*
# Permet d'ouvrir directement l'adresse d'une page, par exemple /admin.
cp index.html 404.html
touch .nojekyll
