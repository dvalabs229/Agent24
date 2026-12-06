# Plan de développement : 24Agent (version allégée)

Principe : simple, léger, livrer vite. Cocher chaque étape une fois terminée.
La v1 (phases A et B) était pour un seul commerçant ; la refonte ci-dessous ajoute les comptes.

## Phase A : l'agent qui répond
- [x] 0. Dépôt + Codespace 2 cœurs + projet MVC + wuzapi + /health
- [ ] 1. Page « Connexion WhatsApp » : statut, QR code, déconnexion (IMessagerie)
- [ ] 2. Webhook : réception, vérification HMAC, journal du payload brut
- [ ] 3. Entités Commerce / Conversation / Message + EF Core + migration,
       enregistrement idempotent (index unique sur l'identifiant du message)
- [ ] 4. Channel<T> + BackgroundService (200 immédiat, ré-enfilage au démarrage)
- [ ] 5. Envoi de texte via IMessagerie : bot écho
- [ ] 6. IFournisseurLlm (Claude Haiku 5.5) : prompt système (fiche commerce
       + garde-fous) et fenêtre glissante des derniers messages

## Phase B : interface minimale
- [ ] 7. Page de configuration : fiche commerce (un champ texte libre :
       produits, tarifs, horaires, ton, consignes)
- [ ] 8. Liste des conversations, détail, bouton Auto / Humain, envoi manuel

## Refonte de l'espace connecté (étapes 1 à 10)
- [x] Vitrine publique, connexion et inscription
- [x] Accueil, Mon WhatsApp, Paramètres, Conversations (liste et fil)
- [x] Message d'attente automatique et conversation « À traiter »
- [x] Pause de l'agent et quota de messages gratuits (`Quota:MessagesGratuits`, `Escalade:*`)
- [x] Temps réel SignalR (client `wwwroot/lib/signalr/signalr.min.js` à télécharger, voir README)
- [x] Finition et relecture

## Décisions prises
- Un seul projet ASP.NET Core MVC (.NET 10), dossiers + interfaces.
- EF Core + SQLite.
- LLM : Anthropic, Claude Haiku 5.5.
- WhatsApp : wuzapi, liaison par QR code (code par numéro plus tard).
- Une seule interface IMessagerie (statut, QR, déconnexion, envoi).
- Nommage : `Agent24` dans le code, `24Agent` à l'écran (appsettings.json).
- Dev : GitHub Codespaces 2 cœurs, ports privés, numéro WhatsApp de test,
  secrets via les secrets Codespaces.
- Passage à l'humain : bouton Auto / Humain (étape 8).
- Comptes (Identity) : chaque compte est lié à un commerce, toute lecture ou écriture est filtrée sur ce commerce.

## Après la v1 (seulement si besoin)
- Comptes (Identity) et plusieurs commerçants
- Catalogue structuré (produits, horaires)
- Liaison par code de numéro
- Relances, logs, tests, hébergement de production,
  conservation et suppression des données, SQLite ou PostgreSQL

## À vérifier dans la doc officielle au moment de coder
- Endpoints wuzapi : création d'utilisateur, connexion, statut, QR, déconnexion
- Forme exacte du payload d'un message entrant wuzapi
- API Anthropic : format de requête, gestion des refus
- Versions des packages NuGet
