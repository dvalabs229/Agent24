using Microsoft.AspNetCore.Mvc;

namespace Agent24.Controllers;

public class WebhookController : Controller
{
    private readonly ILogger<WebhookController> _log;

    public WebhookController(ILogger<WebhookController> log)
    {
        _log = log;
    }

    // Étape 2a : on lit le corps brut (JSON, formulaire ou autre) sans le
    // désérialiser, on journalise tout, et on répond 200 tout de suite.
    // Attention : cette action ne doit avoir AUCUN paramètre. Sinon MVC lance sa
    // liaison de modèle, qui consomme le corps des requêtes de type formulaire.
    [HttpPost("/webhook/wuzapi")]
    public async Task<IActionResult> Wuzapi()
    {
        using var lecteur = new StreamReader(Request.Body);
        var corps = await lecteur.ReadToEndAsync(HttpContext.RequestAborted);

        var entetes = string.Join("\n", Request.Headers.Select(h => $"  {h.Key}: {h.Value}"));

        _log.LogInformation(
            "Webhook wuzapi reçu ({Longueur} caractères)\nEn-têtes :\n{Entetes}\nCorps brut :\n{Corps}",
            corps.Length, entetes, corps);

        return Ok();
    }
}
