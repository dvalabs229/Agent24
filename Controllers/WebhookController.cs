using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Agent24.Data;
using Agent24.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Agent24.Controllers;

public class WebhookController : Controller
{
    private readonly ILogger<WebhookController> _log;
    private readonly WuzapiOptions _opt;
    private readonly IServiceMessages _messages;
    private readonly FileMessages _file;
    private readonly AppDbContext _db;
    private readonly NotificateurConversations _notificateur;

    public WebhookController(
        ILogger<WebhookController> log, IOptions<WuzapiOptions> opt, IServiceMessages messages, FileMessages file, AppDbContext db,
        NotificateurConversations notificateur)
    {
        _notificateur = notificateur;
        _log = log;
        _opt = opt.Value;
        _messages = messages;
        _file = file;
        _db = db;
    }

    // Attention : cette action ne doit avoir AUCUN paramètre. Sinon MVC lance sa
    // liaison de modèle, qui consomme le corps des requêtes de type formulaire.
    //
    // Étape 2b : signature HMAC (sinon 401), puis session attendue.
    // Étape 4a : après l'enregistrement, on enfile l'id du message pour le traitement en arrière-plan.
    // Étape 3b : on analyse le message, on ignore ce qui ne nous concerne pas, on l'enregistre une seule fois.
    // Dans tous les cas où la requête est authentique, on répond 200.
    //
    // Appelé par wuzapi, jamais par un navigateur : ni session (AllowAnonymous), ni jeton anti-falsification
    // (IgnoreAntiforgeryToken : wuzapi envoie un formulaire sans jeton). La protection est la signature HMAC ci-dessous.
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [HttpPost("/webhook/wuzapi")]
    public async Task<IActionResult> Wuzapi()
    {
        // On garde les octets bruts : la signature se calcule sur eux, pas sur du texte reconstruit.
        using var memoire = new MemoryStream();
        await Request.Body.CopyToAsync(memoire, HttpContext.RequestAborted);
        var octets = memoire.ToArray();
        var corps = Encoding.UTF8.GetString(octets);

        // 1. Provenance : sans clé côté application, on refuse tout (jamais d'ouverture par défaut).
        if (string.IsNullOrEmpty(_opt.HmacKey))
        {
            _log.LogError("La variable WUZAPI_HMAC_KEY est absente : webhook refusé.");
            return StatusCode(500);
        }

        if (!SignatureValide(octets))
        {
            _log.LogWarning(
                "Webhook wuzapi refusé : signature absente ou invalide (en-tête x-hmac-signature : {Longueur} caractères reçus)",
                Request.Headers["x-hmac-signature"].ToString().Length);
            return Unauthorized();
        }

        // 2. Commerce : l'événement appartient au commerce dont NomSessionWuzapi est l'instanceName reçu.
        // Le corps est un formulaire : instanceName=commerce-1&jsonData=...&userID=...
        var champs = QueryHelpers.ParseQuery(corps);
        var instance = champs.TryGetValue("instanceName", out var valeurInstance) ? valeurInstance.ToString() : null;

        int? commerceId = null;
        if (!string.IsNullOrEmpty(instance))
        {
            commerceId = await _db.Commerces
                .Where(c => c.NomSessionWuzapi == instance)
                .Select(c => (int?)c.Id)
                .FirstOrDefaultAsync(HttpContext.RequestAborted);
        }

        if (commerceId is null)
        {
            _log.LogWarning("Webhook wuzapi ignoré : aucun commerce pour la session {Instance}", instance ?? "(absente)");
            return Ok();
        }

        // 3. Analyse du message (jamais d'exception : un champ manquant donne simplement null).
        var jsonData = champs.TryGetValue("jsonData", out var valeurJson) ? valeurJson.ToString() : null;
        var msg = LireMessage(jsonData);

        // Une seule ligne par événement, sans aucun contenu : ni texte de message, ni en-tête, ni corps brut.
        _log.LogInformation(
            "Webhook wuzapi : commerce {CommerceId}, événement {Type}, message {Id}, {Caracteres} caractère(s)",
            commerceId, msg.TypeEvenement ?? "(inconnu)", msg.IdMessage ?? "(sans id)", msg.Texte?.Length ?? 0);

        // Changement d'état de la connexion WhatsApp : on prévient la page Mon WhatsApp du commerce.
        if (msg.TypeEvenement is "Connected" or "Disconnected" or "PairSuccess" or "LoggedOut" or "QR")
        {
            await _notificateur.WhatsappMisAJourAsync(commerceId.Value);
            return Ok();
        }

        // 4. Ce qu'on ignore (réponse 200 + une ligne de journal).
        if (msg.TypeEvenement != "Message")
        {
            _log.LogInformation("Événement ignoré : type {Type} (ce n'est pas un message)", msg.TypeEvenement ?? "(inconnu)");
            return Ok();
        }

        if (msg.DeMoi)
        {
            _log.LogInformation("Message ignoré : envoyé par le numéro lié lui-même ({Id})", msg.IdMessage);
            return Ok();
        }

        // On ne garde que les discussions privées : ni groupes, ni statuts, ni chaînes.
        var chatPrive = msg.Chat is not null
            && (msg.Chat.EndsWith("@s.whatsapp.net", StringComparison.Ordinal)
                || msg.Chat.EndsWith("@lid", StringComparison.Ordinal));
        if (msg.Groupe || !chatPrive)
        {
            _log.LogInformation("Message ignoré : discussion non privée ({Chat})", msg.Chat ?? "(inconnue)");
            return Ok();
        }

        if (string.IsNullOrWhiteSpace(msg.Texte))
        {
            _log.LogInformation("Message ignoré : sans texte (image, audio ou autre) ({Id})", msg.IdMessage);
            return Ok();
        }

        if (string.IsNullOrEmpty(msg.IdMessage))
        {
            _log.LogWarning("Message ignoré : identifiant du message absent du payload");
            return Ok();
        }

        // 5. Enregistrement unique. On ne passe pas RequestAborted : même si wuzapi raccroche,
        // on termine l'enregistrement plutôt que de perdre le message.
        var enregistre = await _messages.EnregistrerEntrantAsync(
            commerceId.Value, msg.Chat!, msg.NomClient, msg.IdMessage, msg.Texte, msg.DateMessage ?? DateTime.UtcNow,
            numeroTelephone: msg.NumeroTelephone);

        if (enregistre is null)
            _log.LogInformation("Message {Id} déjà enregistré : doublon ignoré", msg.IdMessage);
        else
        {
            _log.LogInformation("Message {Id} enregistré (conversation {ConversationId})", msg.IdMessage, enregistre.ConversationId);

            // Étape 4a : le traitement se fait en arrière-plan, on répond 200 tout de suite.
            // Jamais pour un doublon : seul un message nouvellement enregistré est enfilé.
            _file.Enfiler(enregistre.Id);
        }

        return Ok();
    }

    // Ce qu'on retient d'un événement wuzapi. Tout est facultatif : un champ absent reste null / false.
    private record MessageWuzapi(
        string? TypeEvenement = null,
        string? IdMessage = null,
        string? Chat = null,
        string? NomClient = null,
        string? Texte = null,
        DateTime? DateMessage = null,
        string? NumeroTelephone = null,
        bool DeMoi = false,
        bool Groupe = false);

    // jsonData ressemble à : { "event": { "Info": {...}, "Message": {...} }, "type": "Message" }
    private static MessageWuzapi LireMessage(string? jsonData)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonData ?? "");
            var racine = doc.RootElement;
            var info = Prop(Prop(racine, "event"), "Info");
            var message = Prop(Prop(racine, "event"), "Message");

            // Texte simple : "conversation". Texte avec réponse citée ou lien : "extendedTextMessage.text".
            var texte = Chaine(Prop(message, "conversation"));
            if (string.IsNullOrWhiteSpace(texte))
                texte = Chaine(Prop(Prop(message, "extendedTextMessage"), "text"));

            DateTime? date = null;
            if (DateTime.TryParse(Chaine(Prop(info, "Timestamp")), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d))
                date = d;

            return new MessageWuzapi(
                TypeEvenement: Chaine(Prop(racine, "type")),
                IdMessage: Chaine(Prop(info, "ID")),
                Chat: Chaine(Prop(info, "Chat")),
                NomClient: Chaine(Prop(info, "PushName")), // nom d'affichage WhatsApp de l'expéditeur
                Texte: texte,
                DateMessage: date,
                NumeroTelephone: NumeroDepuisJid(Chaine(Prop(info, "SenderAlt"))), // vrai numéro quand Chat est un @lid
                DeMoi: Booleen(Prop(info, "IsFromMe")),
                Groupe: Booleen(Prop(info, "IsGroup")));
        }
        catch (JsonException)
        {
            return new MessageWuzapi();
        }
    }

    // "22901020304:12@s.whatsapp.net" -> "22901020304". Tout autre identifiant (@lid, vide) -> null.
    private static string? NumeroDepuisJid(string? jid)
    {
        const string suffixe = "@s.whatsapp.net";
        if (jid is null || !jid.EndsWith(suffixe, StringComparison.Ordinal)) return null;

        var utilisateur = jid[..^suffixe.Length];
        var deuxPoints = utilisateur.IndexOf(':'); // suffixe d'appareil éventuel
        if (deuxPoints >= 0) utilisateur = utilisateur[..deuxPoints];

        return utilisateur.Length > 0 && utilisateur.All(char.IsAsciiDigit) ? utilisateur : null;
    }

    // La propriété demandée, ou un JsonElement vide (ValueKind = Undefined) si elle est absente.
    private static JsonElement Prop(JsonElement parent, string nom) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(nom, out var valeur) ? valeur : default;

    private static string? Chaine(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    private static bool Booleen(JsonElement e) => e.ValueKind == JsonValueKind.True;

    // HMAC-SHA256 du corps brut, comparé à l'en-tête x-hmac-signature (hexadécimal).
    private bool SignatureValide(byte[] corps)
    {
        var recue = Request.Headers["x-hmac-signature"].ToString().Trim();
        if (recue.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase)) recue = recue[7..];
        if (recue.Length == 0) return false;

        byte[] signatureRecue;
        try
        {
            signatureRecue = Convert.FromHexString(recue);
        }
        catch (FormatException)
        {
            return false;
        }

        var attendue = HMACSHA256.HashData(Encoding.UTF8.GetBytes(_opt.HmacKey), corps);
        return CryptographicOperations.FixedTimeEquals(attendue, signatureRecue);
    }
}
