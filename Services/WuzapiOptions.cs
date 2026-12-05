namespace Agent24.Services;

public class WuzapiOptions
{
    public string BaseUrl { get; set; } = "http://localhost:8080";
    // UserName et UserToken : l'utilisateur wuzapi unique de la v1. Ils ne servent QU'À la reprise faite au démarrage
    // (Program.cs) : le premier commerce sans session wuzapi les reçoit dans NomSessionWuzapi et TokenWuzapi,
    // pour que le numéro WhatsApp déjà lié continue de fonctionner. Ensuite, chaque commerce porte son propre
    // utilisateur wuzapi et aucun autre code ne doit lire ces deux valeurs.
    public string UserName { get; set; } = "commerce";
    public string UserToken { get; set; } = "";
    // URL que wuzapi appelle (POST) pour chaque événement reçu.
    public string WebhookUrl { get; set; } = "";
    // Lu depuis la variable d'environnement WUZAPI_ADMIN_TOKEN (secret Codespaces).
    public string AdminToken { get; set; } = "";
    // Lu depuis la variable d'environnement WUZAPI_HMAC_KEY (secret Codespaces).
    // Sert à vérifier la signature x-hmac-signature des webhooks.
    public string HmacKey { get; set; } = "";
}
