using Agent24.Data;
using Agent24.Models;
using Agent24.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Agent24.Controllers;

// Pages publiques : il faut pouvoir s'inscrire et se connecter sans être connecté.
// Deconnexion l'est aussi : après l'expiration de la session, elle ne doit pas renvoyer vers la connexion
// avec une adresse de retour qui n'existe qu'en POST.
[AllowAnonymous]
public class CompteController : Controller
{
    // Fiche de départ d'un nouveau commerce : le commerçant la complète dans la page Configuration.
    private const string FicheModele =
        "Produits, prix et horaires : à compléter par le commerçant. Ton : poli et chaleureux, réponses courtes.";

    private readonly UserManager<ApplicationUser> _utilisateurs;
    private readonly SignInManager<ApplicationUser> _connexion;
    private readonly AppDbContext _db;

    public CompteController(
        UserManager<ApplicationUser> utilisateurs, SignInManager<ApplicationUser> connexion, AppDbContext db)
    {
        _utilisateurs = utilisateurs;
        _connexion = connexion;
        _db = db;
    }

    [HttpGet]
    public IActionResult Inscription() => View(new InscriptionViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Inscription(InscriptionViewModel vm)
    {
        if (!ModelState.IsValid) return View(vm);

        // Le nom d'utilisateur est l'adresse e-mail.
        var email = vm.Email.Trim();

        // Commerce + utilisateur dans une même transaction : si la création du compte échoue
        // (e-mail déjà pris, mot de passe refusé...), le commerce n'est pas créé non plus.
        // UserManager utilise le même AppDbContext, donc la même transaction.
        await using var transaction = await _db.Database.BeginTransactionAsync();

        // Reprise des données de la v1 : un commerce que personne ne possède encore est donné
        // au TOUT PREMIER compte de l'application (le nom saisi ne l'écrase pas). Dès qu'un compte existe,
        // chaque inscription crée son propre commerce : un nouvel inscrit ne reçoit jamais un commerce
        // (conversations, numéro WhatsApp) qu'il n'a pas créé, même si un commerce est sans propriétaire.
        Commerce? commerce = null;
        if (!await _db.Users.AnyAsync())
        {
            commerce = await _db.Commerces
                .Where(c => !_db.Users.Any(u => u.CommerceId == c.Id))
                .OrderBy(c => c.Id)
                .FirstOrDefaultAsync();
        }

        if (commerce is null)
        {
            commerce = new Commerce { Nom = vm.NomCommerce.Trim(), FicheCommerce = FicheModele };
            _db.Commerces.Add(commerce);
            await _db.SaveChangesAsync(); // pour obtenir l'Id du commerce

            // Son utilisateur wuzapi (nom "commerce-<Id>" et jeton aléatoire), dans la même transaction.
            commerce.GenererSessionWuzapi();
            await _db.SaveChangesAsync();
        }

        var utilisateur = new ApplicationUser { UserName = email, Email = email, CommerceId = commerce.Id };

        var resultat = await _utilisateurs.CreateAsync(utilisateur, vm.MotDePasse);
        if (!resultat.Succeeded)
        {
            await transaction.RollbackAsync();
            _db.ChangeTracker.Clear(); // oublie le commerce annulé
            foreach (var message in resultat.Errors.Select(e => e.Description).Distinct())
                ModelState.AddModelError(string.Empty, message);
            return View(vm);
        }

        await transaction.CommitAsync();

        // Session de 14 jours (voir ConfigureApplicationCookie) : on connecte directement le nouveau compte.
        await _connexion.SignInAsync(utilisateur, isPersistent: true);
        return RedirectToAction("Index", "Home");
    }

    [HttpGet]
    public IActionResult Connexion(string? returnUrl = null) =>
        View(new ConnexionViewModel { ReturnUrl = returnUrl });

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Connexion(ConnexionViewModel vm)
    {
        if (!ModelState.IsValid) return View(vm);

        // lockoutOnFailure: true : après trop d'échecs, le compte est verrouillé quelques minutes.
        var resultat = await _connexion.PasswordSignInAsync(
            vm.Email.Trim(), vm.MotDePasse, isPersistent: true, lockoutOnFailure: true);

        if (resultat.Succeeded)
        {
            // Jamais de redirection vers un autre site : seulement une adresse de cette application.
            if (!string.IsNullOrEmpty(vm.ReturnUrl) && Url.IsLocalUrl(vm.ReturnUrl))
                return LocalRedirect(vm.ReturnUrl);
            return RedirectToAction("Index", "Home");
        }

        // Même message pour un e-mail inconnu et pour un mauvais mot de passe : on ne révèle pas quels comptes existent.
        ModelState.AddModelError(string.Empty, resultat.IsLockedOut
            ? "Trop de tentatives échouées : le compte est verrouillé pendant quelques minutes. Réessayez plus tard."
            : "Adresse e-mail ou mot de passe incorrect.");
        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deconnexion()
    {
        await _connexion.SignOutAsync();
        return RedirectToAction("Accueil", "Vitrine");
    }
}
