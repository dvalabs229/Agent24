using Agent24.Models;
using Agent24.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Agent24.Controllers;

// Pages publiques : il faut pouvoir s'inscrire et se connecter sans être connecté.
// Deconnexion l'est aussi : après l'expiration de la session, elle ne doit pas renvoyer vers la connexion
// avec une adresse de retour qui n'existe qu'en POST.
[AllowAnonymous]
public class CompteController : Controller
{
    private readonly UserManager<ApplicationUser> _utilisateurs;
    private readonly SignInManager<ApplicationUser> _connexion;

    public CompteController(UserManager<ApplicationUser> utilisateurs, SignInManager<ApplicationUser> connexion)
    {
        _utilisateurs = utilisateurs;
        _connexion = connexion;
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
        var utilisateur = new ApplicationUser { UserName = email, Email = email };

        var resultat = await _utilisateurs.CreateAsync(utilisateur, vm.MotDePasse);
        if (!resultat.Succeeded)
        {
            foreach (var message in resultat.Errors.Select(e => e.Description).Distinct())
                ModelState.AddModelError(string.Empty, message);
            return View(vm);
        }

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
        return RedirectToAction(nameof(Connexion));
    }
}
