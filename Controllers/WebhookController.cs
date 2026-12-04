using System.Security.Cryptography;
using System.Text;
using Agent24.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace Agent24.Controllers;

public class WebhookController : Controller
{
    private readonly ILogger<WebhookController> _log;
    private readonly WuzapiOptions _opt;

    public WebhookController(ILogger<WebhookController> log, IOptions<WuzapiOptions> opt)
    {
        _log = log;
        _opt = opt.Value;
    }

    // Étape 2a : on lit le corps brut sans le désérialiser.
    // Attention : cette action ne doit avoir AUCUN paramètre. Sinon MVC lance sa
    // liaison de modèle, qui consomme le corps des requêtes de type formulaire.
    //
    // Étape 2b :
    //  1. on vérifie la signature HMAC (sinon 401) ;
    //  2. on ignore (200) les événements d'une autre session wuzapi.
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

        // 2. Session : on ne traite que les événements de notre utilisateur wuzapi.
        var instance = LireInstance(corps);
        if (!string.Equals(instance, _opt.UserName, StringComparison.Ordinal))
        {
            _log.LogWarning(
                "Webhook wuzapi ignoré : session {Instance} différente de la session attendue {Attendue}",
                instance ?? "(absente)", _opt.UserName);
            return Ok();
        }

        var entetes = string.Join("\n", Request.Headers.Select(h => $"  {h.Key}: {h.Value}"));

        _log.LogInformation(
            "Webhook wuzapi reçu ({Longueur} caractères)\nEn-têtes :\n{Entetes}\nCorps brut :\n{Corps}",
            corps.Length, entetes, corps);

        return Ok();
    }

    // HMAC-SHA256 du corps brut, comparé à l'en-tête x-hmac-signature (hexadécimal d'après
    // l'implémentation de wuzapi ; l'encodage n'est pas précisé dans sa doc : à vérifier).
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

    // Le corps est un formulaire : instanceName=commerce&jsonData=...&userID=...
    // instanceName est le nom de l'utilisateur wuzapi (Wuzapi:UserName).
    private static string? LireInstance(string corps)
    {
        var champs = QueryHelpers.ParseQuery(corps);
        return champs.TryGetValue("instanceName", out var valeur) ? valeur.ToString() : null;
    }
}
