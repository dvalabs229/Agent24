# 24Agent (code : Agent24)

Agent commercial conversationnel sur WhatsApp pour commerçants.
ASP.NET Core MVC (.NET 10) + EF Core/SQLite + wuzapi + Claude Haiku 5.5.

## Démarrer dans un Codespace

1. Crée le secret Codespaces `WUZAPI_ADMIN_TOKEN` (chaîne aléatoire longue)
   avant de créer le Codespace, ou saisis-le quand il est demandé.
2. Lance wuzapi :
   `docker compose -f wuzapi/docker-compose.yml up -d`
3. Lance l'application : `dotnet run`
4. Ouvre le port 5119 : `/` (accueil) et `/health` (doit afficher `{"statut":"ok"}`).
5. wuzapi tourne sur le port 8080.

L'application appelle wuzapi sur `http://localhost:8080`.
wuzapi appelle l'application (webhook) sur `http://host.docker.internal:5119`.
