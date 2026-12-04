using Agent24.Data;
using Agent24.Models;
using Agent24.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Agent24.Controllers;

public class CommerceController : Controller
{
    private readonly AppDbContext _db;

    public CommerceController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var commerce = await ObtenirCommerceAsync(ct);
        if (commerce is null) return NotFound();

        return View(new ConfigurationCommerceViewModel
        {
            Nom = commerce.Nom,
            FicheCommerce = commerce.FicheCommerce
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(ConfigurationCommerceViewModel vm, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(vm);

        var commerce = await ObtenirCommerceAsync(ct);
        if (commerce is null) return NotFound();

        commerce.Nom = vm.Nom.Trim();
        commerce.FicheCommerce = vm.FicheCommerce.Trim();
        await _db.SaveChangesAsync(ct);

        // Post/Redirect/Get : un rafraîchissement de la page ne renvoie pas le formulaire.
        TempData["Confirmation"] = "La configuration a été enregistrée. L'agent l'utilisera dès le prochain message client.";
        return RedirectToAction(nameof(Index));
    }

    // Version 1 : un seul commerce, le premier de la base (créé au démarrage de l'application).
    private Task<Commerce?> ObtenirCommerceAsync(CancellationToken ct) =>
        _db.Commerces.OrderBy(c => c.Id).FirstOrDefaultAsync(ct);
}
