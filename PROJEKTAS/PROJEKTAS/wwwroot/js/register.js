const form = document.getElementById("registerForm");
const button = form.querySelector("button");
const message = document.getElementById("message");

form.addEventListener("submit", register);

async function register(event) {
    event.preventDefault();
    if (button.disabled) return;

    const fields = new FormData(form);
    const account = {
        userName: fields.get("userName"),
        email: fields.get("email"),
        password: fields.get("password")
    };

    button.disabled = true;
    message.textContent = "Kuriama paskyra…";
    try {
        const response = await fetch("/api/authentication/register-user", {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify(account)
        });

        if (response.status === 201) {
            form.reset();
            form.hidden = true;
            message.textContent = "Paskyra sukurta. Dabar gali prisijungti.";
        } else if (response.status === 400) {
            message.textContent = await registrationErrors(response);
        } else {
            message.textContent = "Registracija nepavyko (HTTP " + response.status + ").";
        }
    } catch {
        message.textContent = "Nepavyko gauti atsakymo iš serverio.";
    } finally {
        button.disabled = false;
    }
}

// Serveris gali grąžinti vieną tekstą arba kelių klaidų sąrašą.
async function registrationErrors(response) {
    const type = response.headers.get("content-type") || "";
    if (!type.includes("json")) return response.text();

    const errors = await response.json();
    const messages = [];
    if (Array.isArray(errors)) {
        for (const error of errors) {
            if (error.description) messages.push(error.description);
        }
    }
    if (messages.length === 0) return "Patikrink įvestus registracijos duomenis.";
    return messages.join(" ");
}
