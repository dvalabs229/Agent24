using Agent24.Services;
using Agent24.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace Agent24.Controllers;

public class WhatsappController : Controller
{
    private readonly IMessagerie _messagerie;

    public WhatsappController(IMessagerie messagerie)
    {
        _messagerie = messagerie;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var vm = new ConnexionWhatsAppViewModel();
        try
        {
            var statut = await _messagerie.ObtenirStatutAsync(ct);
            vm.Lie = statut.Lie;

            if (!statut.Lie)
            {
                if (!statut.Connecte) await _messagerie.ConnecterAsync(ct);
                vm.Qr = await _messagerie.ObtenirQrAsync(ct);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            vm.Erreur = "Impossible de joindre wuzapi. Vérifiez qu'il est démarré (port 8080).";
        }
        catch (InvalidOperationException ex)
        {
            vm.Erreur = ex.Message;
        }

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deconnecter(CancellationToken ct)
    {
        try
        {
            await _messagerie.DeconnecterAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // La page Index affichera l'erreur si wuzapi est injoignable.
        }
        return RedirectToAction(nameof(Index));
    }
}
