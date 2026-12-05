// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.

// Bouton Afficher / Masquer : data-afficher-mdp contient l'id du champ mot de passe à basculer.
document.addEventListener("click", function (e) {
  var bouton = e.target.closest("[data-afficher-mdp]");
  if (!bouton) return;
  var champ = document.getElementById(bouton.dataset.afficherMdp);
  if (!champ) return;
  var masque = champ.type === "password";
  champ.type = masque ? "text" : "password";
  bouton.textContent = masque ? "Masquer" : "Afficher";
});
