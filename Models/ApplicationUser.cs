using Microsoft.AspNetCore.Identity;

namespace Agent24.Models;

// Compte d'un commerçant. Pour l'instant, uniquement les champs d'Identity (e-mail, mot de passe...).
// Le nom d'utilisateur est l'adresse e-mail.
public class ApplicationUser : IdentityUser
{
}
