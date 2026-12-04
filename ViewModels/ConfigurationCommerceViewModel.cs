using System.ComponentModel.DataAnnotations;

namespace Agent24.ViewModels;

public class ConfigurationCommerceViewModel
{
    [Required(ErrorMessage = "Le nom du commerce est obligatoire.")]
    [StringLength(100, ErrorMessage = "Le nom du commerce ne doit pas dépasser {1} caractères.")]
    [Display(Name = "Nom du commerce")]
    public string Nom { get; set; } = "";

    // Envoyée au LLM à chaque message : la limiter maîtrise le coût.
    [Required(ErrorMessage = "La fiche du commerce est obligatoire.")]
    [StringLength(6000, ErrorMessage = "La fiche du commerce ne doit pas dépasser {1} caractères.")]
    [Display(Name = "Fiche du commerce")]
    public string FicheCommerce { get; set; } = "";
}
