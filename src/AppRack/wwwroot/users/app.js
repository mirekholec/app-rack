// Users: list, add, change password and delete. Talks to /api/users (not to app data storage, so password
// hashes never leave the server). Only the admin (the first user) manages other users; everyone else can change
// just their own password.
(function() {
  "use strict";

  var list = document.getElementById("users");
  var errorBox = document.getElementById("error");
  var form = document.getElementById("add-form");
  var usernameInput = document.getElementById("username");
  var passwordInput = document.getElementById("password");
  var dateFormat = new Intl.DateTimeFormat("en-US", { year: "numeric", month: "short", day: "numeric" });

  var currentUserId = null;
  var currentUserIsAdmin = false;

  function showError(message) {
    errorBox.textContent = message || "";
    errorBox.hidden = !message;
  }

  // Calls the API; a failed response throws an Error with the server's message.
  async function api(method, url, body) {
    var init = { method: method, headers: {} };
    if (body !== undefined) {
      init.headers["Content-Type"] = "application/json";
      init.body = JSON.stringify(body);
    }

    var response = await AppRackStorage.request(url, init);
    if (!response.ok) {
      throw await AppRackStorage.failure(response, "The request");
    }

    return response.status === 204 ? null : response.json();
  }

  // Runs an action and shows its error; returns true when it succeeded.
  async function run(action) {
    try {
      await action();
      showError("");
      return true;
    } catch (error) {
      if (!error.loginRequired) showError(error.message);
      return false;
    }
  }

  function button(label, className, onClick) {
    var element = document.createElement("button");
    element.type = "button";
    element.className = "btn btn-small " + className;
    element.textContent = label;
    element.addEventListener("click", onClick);
    return element;
  }

  function togglePasswordForm(user, item) {
    var existing = item.querySelector(".password-form");
    if (existing) {
      existing.remove();
      return;
    }

    var editor = document.createElement("form");
    editor.className = "password-form";
    var input = document.createElement("input");
    input.type = "password";
    input.minLength = 12;
    input.maxLength = 128;
    input.required = true;
    input.autocomplete = "new-password";
    input.placeholder = "New password for " + user.username;
    input.setAttribute("aria-label", "New password for " + user.username);
    var save = document.createElement("button");
    save.type = "submit";
    save.className = "btn btn-small";
    save.textContent = "Save";
    editor.append(input, save);
    editor.addEventListener("submit", async function(event) {
      event.preventDefault();
      if (await run(function() { return api("PUT", "/api/users/" + user.id + "/password", { password: input.value }); })) {
        editor.remove();
      }
    });
    item.append(editor);
    input.focus();
  }

  function badge(text) {
    var element = document.createElement("span");
    element.className = "badge";
    element.textContent = text;
    return element;
  }

  function render(users) {
    list.replaceChildren();
    users.forEach(function(user) {
      var item = document.createElement("li");
      item.className = "user";

      var row = document.createElement("div");
      row.className = "user-row";
      var name = document.createElement("span");
      name.className = "user-name";
      name.textContent = user.username;
      row.append(name);

      if (user.isAdmin) row.append(badge("admin"));
      if (user.id === currentUserId) row.append(badge("you"));

      var created = document.createElement("span");
      created.className = "user-created";
      created.textContent = "since " + dateFormat.format(new Date(user.created));

      var actions = document.createElement("div");
      actions.className = "user-actions";
      if (currentUserIsAdmin || user.id === currentUserId) {
        actions.append(button("Change password", "btn-secondary", function() { togglePasswordForm(user, item); }));
      }
      if (currentUserIsAdmin && user.id !== currentUserId) {
        actions.append(button("Delete", "btn-danger", function() { remove(user); }));
      }

      row.append(created, actions);
      item.append(row);
      list.append(item);
    });
  }

  async function refresh() {
    var payload = await api("GET", "/api/users");
    render(payload.items);
  }

  async function remove(user) {
    if (!window.confirm("Delete the user \"" + user.username + "\"?")) return;
    await run(async function() {
      await api("DELETE", "/api/users/" + user.id);
      await refresh();
    });
  }

  form.addEventListener("submit", async function(event) {
    event.preventDefault();
    var added = await run(async function() {
      await api("POST", "/api/users", { username: usernameInput.value, password: passwordInput.value });
      await refresh();
    });
    if (added) form.reset();
  });

  (async function load() {
    var loaded = await run(async function() {
      var me = await AppRackStorage.requireLogin();
      currentUserId = me.id;
      currentUserIsAdmin = me.isAdmin;
      form.hidden = !me.isAdmin;
      await refresh();
    });
    if (loaded || !errorBox.hidden) {
      document.documentElement.classList.remove("login-pending");
    }
  })();
})();
