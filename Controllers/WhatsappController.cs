using Agent24.Services;
using Agent24.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace Agent24.Controllers;

public class WhatsappController : Controller
{
    private readonly IMessagerie _messagerie;
    private readonly ICommerceCourant _commerceCourant;
    private readonly ILogger<WhatsappController> _log;

    public WhatsappController(IMessagerie messagerie, ICommerceCourant commerceCourant, ILogger<WhatsappController> log)
    {
        _messagerie = messagerie;
        _commerceCourant = commerceCourant;
        _log = log;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        // Le commerce de l'utilisateur connecté : c'est sa session wuzapi (son numéro WhatsApp) qui est utilisée.
        var commerce = await _commerceCourant.ObtenirCommerceAsync(ct);

        var vm = new ConnexionWhatsAppViewModel();
        try
        {
            var statut = await _messagerie.ObtenirStatutAsync(commerce, ct);
            vm.Lie = statut.Lie;

            if (!statut.Lie)
            {
                if (!statut.Connecte) await _messagerie.ConnecterAsync(commerce, ct);
                vm.Qr = await _messagerie.ObtenirQrAsync(commerce, ct);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            vm.Erreur = "Impossible de joindre wuzapi. Vérifiez qu'il est démarré (port 8080).";
        }
        catch (InvalidOperationException ex)
        {
            // Le détail (variable absente, commerce sans session wuzapi...) reste dans le journal :
            // il n'est jamais affiché au commerçant.
            _log.LogWarning(ex, "Connexion WhatsApp indisponible (commerce {CommerceId})", commerce.Id);
            vm.Erreur = "La connexion WhatsApp est momentanément indisponible. Réessayez dans quelques instants.";
        }

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deconnecter(CancellationToken ct)
    {
        var commerce = await _commerceCourant.ObtenirCommerceAsync(ct);
        try
        {
            await _messagerie.DeconnecterAsync(commerce, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // La page Index affichera l'erreur si wuzapi est injoignable.
        }
        return RedirectToAction(nameof(Index));
    }
}
