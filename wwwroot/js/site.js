// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.

// Bouton œil : data-afficher-mdp contient l'id du champ mot de passe à basculer.
document.addEventListener("click", function (e) {
  var bouton = e.target.closest("[data-afficher-mdp]");
  if (!bouton) return;
  var champ = document.getElementById(bouton.dataset.afficherMdp);
  if (!champ) return;
  var masque = champ.type === "password";
  champ.type = masque ? "text" : "password";
  bouton.setAttribute("aria-pressed", masque ? "true" : "false");
  bouton.setAttribute("aria-label", masque ? "Masquer le mot de passe" : "Afficher le mot de passe");
});

// Apparition douce au défilement : les éléments marqués data-reveler s'affichent quand ils entrent à l'écran.
(function () {
  var elements = document.querySelectorAll("[data-reveler]");
  if (!elements.length || !("IntersectionObserver" in window)) return;
  if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;

  var observateur = new IntersectionObserver(function (entrees) {
    entrees.forEach(function (entree) {
      if (entree.isIntersecting) {
        entree.target.classList.add("visible");
        observateur.unobserve(entree.target);
      }
    });
  }, { threshold: 0.15 });

  elements.forEach(function (element) {
    element.classList.add("reveler");
    observateur.observe(element);
  });
})();
