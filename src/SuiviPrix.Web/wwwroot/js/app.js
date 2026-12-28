// Connexion Google (Google Identity Services) et mesure de la largeur du graphique.
(() => {
    const CLE = 'suivi-jeton';
    let chargement, recepteur;

    const chargerGoogle = () => chargement ??= new Promise((ok, echec) => {
        const s = document.createElement('script');
        s.src = 'https://accounts.google.com/gsi/client?hl=fr';
        s.onload = ok;
        s.onerror = () => { chargement = null; echec(new Error('Google est injoignable.')); };
        document.head.append(s);
    });

    window.suivi = {
        jeton: () => sessionStorage.getItem(CLE),
        garderJeton: j => sessionStorage.setItem(CLE, j),
        oublier: () => {
            sessionStorage.removeItem(CLE);
            window.google?.accounts.id.disableAutoSelect();
        },
        afficherBouton: async (clientId, id, dotnet) => {
            const premier = !recepteur;
            recepteur = dotnet;
            await chargerGoogle();
            if (premier) google.accounts.id.initialize({
                client_id: clientId,
                auto_select: true,
                callback: r => recepteur.invokeMethodAsync('RecevoirJeton', r.credential),
            });
            const el = document.getElementById(id);
            if (!el) return;
            google.accounts.id.renderButton(el, { theme: 'outline', size: 'large', text: 'signin_with', locale: 'fr' });
            google.accounts.id.prompt();
        },
        suivreLargeur: (el, dotnet) => {
            const o = new ResizeObserver(e => {
                if (!el.isConnected) return o.disconnect();
                dotnet.invokeMethodAsync('Redimensionner', Math.round(e[0].contentRect.width)).catch(() => o.disconnect());
            });
            o.observe(el);
        },
    };
})();
