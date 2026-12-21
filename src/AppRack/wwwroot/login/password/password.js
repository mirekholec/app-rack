// Required new password after signing in with a weak one (such as admin / admin). Posts to /api/me/password and
// then continues to the page the user came from (returnUrl).
(function() {
  "use strict";

  var form = document.getElementById("password-form");
  var passwordInput = document.getElementById("password");
  var repeatInput = document.getElementById("repeat");
  var errorBox = document.getElementById("error");
  var button = form.querySelector("button");

  // Only a path on this server, so the page cannot send the user to another site.
  function returnUrl() {
    var url = new URLSearchParams(window.location.search).get("returnUrl") || "";
    return url.charAt(0) === "/" && url.indexOf("//") !== 0 && url.indexOf("/\\") !== 0 ? url : "/";
  }

  function showError(message) {
    errorBox.textContent = message || "";
    errorBox.hidden = !message;
  }

  async function failureMessage(response) {
    try {
      var payload = await response.json();
      if (payload && payload.message) return payload.message;
    } catch (ignored) {
      // The body is not JSON; use the generic message.
    }

    return "Saving the password failed (" + response.status + ").";
  }

  form.addEventListener("submit", async function(event) {
    event.preventDefault();
    if (passwordInput.value !== repeatInput.value) {
      showError("The passwords do not match.");
      return;
    }

    button.disabled = true;
    try {
      var response = await fetch("/api/me/password", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ password: passwordInput.value })
      });
      if (response.status === 401) {
        window.location.href = "/login/?returnUrl=" + encodeURIComponent(returnUrl());
        return;
      }

      if (!response.ok) {
        showError(await failureMessage(response));
        return;
      }

      window.location.href = returnUrl();
    } catch (error) {
      showError("Saving the password failed. Check the connection and try again.");
    } finally {
      button.disabled = false;
    }
  });
})();
