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
    [HttpPost("/webhook/wuzapi")]
    public async Task<IActionResult> Wuzapi(CancellationToken ct)
    {
        using var lecteur = new StreamReader(Request.Body);
        var corps = await lecteur.ReadToEndAsync(ct);

        var entetes = string.Join("\n", Request.Headers.Select(h => $"  {h.Key}: {h.Value}"));

        _log.LogInformation(
            "Webhook wuzapi reçu ({Longueur} caractères)\nEn-têtes :\n{Entetes}\nCorps brut :\n{Corps}",
            corps.Length, entetes, corps);

        return Ok();
    }
}
