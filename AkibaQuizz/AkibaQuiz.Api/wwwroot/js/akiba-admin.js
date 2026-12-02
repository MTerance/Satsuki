import { confirmAction } from "./akiba-dialog.js";

let submittingForms = new WeakSet();

const confirmedForms = new WeakSet();

let confirmationPending = false;


// ==========================================
// PROTECTION CONTRE LES DOUBLES SOUMISSIONS
// ==========================================

function lockForm(form, event) {

    submittingForms.add(form);

    form.setAttribute("data-akiba-submitting", "true");

    // Si un autre gestionnaire annule la soumission,
    // retirer le verrou.

    queueMicrotask(() => {

        if (event.defaultPrevented) {
            unlockForm(form);
        }

    });
}


function unlockForm(form) {

    submittingForms.delete(form);

    form.removeAttribute("data-akiba-submitting");
}


// ==========================================
// CONFIRMATION D'UNE SOUMISSION
// ==========================================

async function confirmAndSubmit(form, submitter) {

    confirmationPending = true;

    try {

        const accepted = await confirmAction({

            title:
                form.dataset.akibaConfirmTitle
                ?? "Confirmation",

            message:
                form.dataset.akibaConfirmMessage
                ?? "Confirmer cette opération ?",

            confirmLabel:
                form.dataset.akibaConfirmLabel
                ?? "Confirmer",

            variant:
                form.dataset.akibaConfirmVariant
                ?? "primary"

        });

        if (!accepted || !form.isConnected) {

            if (submitter?.isConnected) {
                submitter.focus();
            }

            return;
        }

        // Ne pas soumettre si le bouton d'origine
        // a été supprimé ou déplacé.

        if (submitter && submitter.form !== form) {
            return;
        }

        confirmedForms.add(form);

        try {

            // Conserve la validation HTML native,
            // le bouton d'origine et ses paramètres.

            if (submitter) {
                form.requestSubmit(submitter);
            }
            else {
                form.requestSubmit();
            }

        }
        finally {

            confirmedForms.delete(form);

        }

    }
    catch (error) {

        console.error(
            "[AkibaAdmin] Confirmation error",
            error
        );

        unlockForm(form);

    }
    finally {

        confirmationPending = false;

    }
}


// ==========================================
// GESTION CENTRALISEE DES FORMULAIRES
// ==========================================

function handleSubmit(event) {

    const form = event.target;

    if (!(form instanceof HTMLFormElement)) {
        return;
    }

    const requiresConfirmation =
        form.hasAttribute("data-akiba-confirm");

    const submitOnce =
        form.hasAttribute("data-akiba-submit-once");

    // Ignorer tous les autres formulaires.

    if (!requiresConfirmation && !submitOnce) {
        return;
    }

    if (event.defaultPrevented) {
        return;
    }

    // Empêcher une nouvelle soumission.

    if (submittingForms.has(form)) {

        event.preventDefault();

        return;
    }

    // Demander une confirmation si nécessaire.

    if (requiresConfirmation &&
        !confirmedForms.has(form)) {

        event.preventDefault();

        if (confirmationPending) {
            return;
        }

        void confirmAndSubmit(
            form,
            event.submitter
        );

        return;
    }

    // Verrouiller uniquement la soumission autorisée.

    if (submitOnce) {
        lockForm(form, event);
    }
}


// ==========================================
// RESTAURATION DE LA PAGE
// ==========================================

function resetSubmissionStates() {

    submittingForms = new WeakSet();

    document.querySelectorAll(
        "form[data-akiba-submitting]"
    ).forEach(form => {

        form.removeAttribute(
            "data-akiba-submitting"
        );

    });
}


// ==========================================
// INITIALISATION
// ==========================================

document.addEventListener(
    "submit",
    handleSubmit
);

window.addEventListener(
    "pageshow",
    resetSubmissionStates
);