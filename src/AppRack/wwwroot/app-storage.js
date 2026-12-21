// App Rack storage client, shared by all mini apps. Load it with <script src="../app-storage.js"></script>.
//
// Data are JSON documents addressed as {app}/{type}/{key} on /api/data. Every type must be registered in
// src/AppRack/Apps/Schemas/types.json. Apps work with the JSON text:
//
//   const storage = AppRackStorage.create("my-app");
//   const doc = storage.doc("settings");          // key "default": the only document of the type
//   const text = await doc.load();                 // JSON text, or null when it does not exist yet
//   await doc.save(JSON.stringify({ version: 1 }));
//
// Every save sends the revision the page last saw. When another window changed the document meanwhile, save fails
// with error.conflict and the app must ask the user to reload, never overwrite blindly.
//
// Test mode: <script src="../app-storage.js" data-test-mode></script> keeps the documents in this browser's
// localStorage instead of the database, with the same API, and shows a note on the page. The login is still required.
// Remove the attribute to switch the app to the database; data from test mode is not moved.
(function(global) {
  "use strict";

  var script = global.document && global.document.currentScript;
  var TEST_MODE = !!(script && script.hasAttribute("data-test-mode"));
  var TEST_PREFIX = "app-rack-test:";

  var DEFAULT_KEY = "default";
  var CONFLICT_MESSAGE = "The data was changed in another window or device. Reload the page so you do not overwrite those changes.";

  function dataUrl(app, type, key) {
    var url = "/api/data/" + encodeURIComponent(app) + "/" + encodeURIComponent(type);
    return key === undefined ? url : url + "/" + encodeURIComponent(key);
  }

  function withQuery(url, parameters) {
    var query = Object.keys(parameters)
      .filter(function(name) { return parameters[name] !== undefined && parameters[name] !== null && parameters[name] !== ""; })
      .map(function(name) { return name + "=" + encodeURIComponent(parameters[name]); });
    return query.length ? url + "?" + query.join("&") : url;
  }

  // The API returns the document as an object, apps get its text.
  function documentText(value) {
    return value === undefined || value === null ? null : JSON.stringify(value);
  }

  function redirectTo(page) {
    var location = global.location;
    var returnUrl = location.pathname + location.search + location.hash;
    location.href = page + "?returnUrl=" + encodeURIComponent(returnUrl);
  }

  function redirectError(message) {
    var error = new Error(message);
    error.loginRequired = true;
    return error;
  }

  // fetch() for App Rack APIs. An expired login must never look like empty data (the app could overwrite it),
  // so 401 redirects to the login page and throws an error with loginRequired = true. A user who signed in with a
  // weak password (403 with X-Password-Change-Required) is sent to set a new password the same way.
  async function request(url, init) {
    var response = await fetch(url, init);
    if (response.status === 401) {
      redirectTo("/login/");
      throw redirectError("You are signed out. Redirecting to the login page...");
    }

    if (response.status === 403 && response.headers.get("X-Password-Change-Required")) {
      redirectTo("/login/password/");
      throw redirectError("Set a new password first. Redirecting...");
    }

    return response;
  }

  // Error from a failed response, with the server's message when it sent one.
  async function failure(response, action) {
    if (response.status === 412) {
      var conflict = new Error(CONFLICT_MESSAGE);
      conflict.conflict = true;
      return conflict;
    }

    var message = action + " failed (" + response.status + ").";
    try {
      var payload = await response.json();
      if (payload && payload.message) message = payload.message;
    } catch (ignored) {
      // The body is not JSON; keep the generic message.
    }

    return new Error(message);
  }

  // The signed-in user { id, username }. A page without its own data calls it to require a login.
  async function requireLogin() {
    var response = await request("/api/me");
    if (!response.ok) {
      throw await failure(response, "Checking the login");
    }

    return response.json();
  }

  function documentRequest(method, value, revision) {
    var headers = { "Content-Type": "application/json" };
    if (typeof revision === "number") {
      headers["If-Match"] = "\"" + revision + "\"";
    }

    return { method: method, headers: headers, body: String(value) };
  }

  // One document. Remembers the revision of the last load or save and sends it in If-Match, so it overwrites only
  // what it has seen. Revision undefined = unknown, null = the document does not exist; in both cases save only
  // creates it. Operations on one document run one after another in the order they were called.
  function createDocument(app, type, key) {
    var url = dataUrl(app, type, key);
    var state = { revision: undefined };
    var queue = Promise.resolve();

    function enqueue(operation) {
      var next = queue.then(operation, operation);
      queue = next.catch(function() {});
      return next;
    }

    var handle = {
      type: type,
      key: key,

      // The document's JSON text, or null when it does not exist.
      load: function() {
        return enqueue(async function() {
          var response = await request(url);
          if (response.status === 404) {
            state.revision = null;
            return null;
          }

          if (!response.ok) {
            throw await failure(response, "Loading data");
          }

          var payload = await response.json();
          state.revision = payload.revision;
          return documentText(payload.value);
        });
      },

      // Saves the whole document (JSON text of an object).
      save: function(value) {
        return enqueue(async function() {
          var response = await request(url, documentRequest("PUT", value, state.revision));
          if (!response.ok) {
            throw await failure(response, "Saving data");
          }

          var payload = await response.json();
          state.revision = payload.revision;
        });
      },

      // Deletes the document in the revision the page has seen.
      remove: function() {
        return enqueue(async function() {
          if (typeof state.revision !== "number") {
            if (state.revision === null) return;
            throw new Error("Load the document before deleting it.");
          }

          var response = await request(url, {
            method: "DELETE",
            headers: { "If-Match": "\"" + state.revision + "\"" }
          });
          if (!response.ok && response.status !== 404) {
            throw await failure(response, "Deleting data");
          }

          state.revision = null;
        });
      }
    };

    return { handle: handle, state: state };
  }

  // Test mode store: the same API as create(), documents in localStorage under app-rack-test:{app}/{type}/{key}.
  function createLocal(app) {
    var login = null;

    function ensureLogin() {
      if (!login) {
        login = requireLogin().then(showTestModeNote);
        login.catch(function() { login = null; });
      }

      return login;
    }

    function storageKey(type, key) {
      return TEST_PREFIX + app + "/" + type + "/" + key;
    }

    // Keeps the date of a record with key "id" (options.date of create) like the server does.
    function write(type, key, value, date) {
      JSON.parse(value); // Fails on text that is not JSON, before anything is stored.
      var previous = global.localStorage.getItem(storageKey(type, key));
      var stored = {
        value: String(value),
        date: date || (previous ? JSON.parse(previous).date : undefined),
        updated: new Date().toISOString()
      };
      global.localStorage.setItem(storageKey(type, key), JSON.stringify(stored));
    }

    function inRange(key, options) {
      var from = options.from, to = options.to;
      if (from && key.slice(0, from.length) < from) return false;
      if (to && key.slice(0, to.length) > to) return false;
      return true;
    }

    return {
      doc: function(type, key) {
        key = key === undefined ? DEFAULT_KEY : String(key);
        return {
          type: type,
          key: key,
          load: async function() {
            await ensureLogin();
            var stored = global.localStorage.getItem(storageKey(type, key));
            return stored === null ? null : JSON.parse(stored).value;
          },
          save: async function(value) {
            await ensureLogin();
            write(type, key, value);
          },
          remove: async function() {
            await ensureLogin();
            global.localStorage.removeItem(storageKey(type, key));
          }
        };
      },

      // Filters by date like the server: the key of a day or month document, the date given to create() otherwise.
      list: async function(type, options) {
        await ensureLogin();
        options = options || {};
        var prefix = storageKey(type, "");
        var items = [];
        for (var index = 0; index < global.localStorage.length; index++) {
          var name = global.localStorage.key(index);
          if (name.indexOf(prefix) !== 0) continue;
          var stored = JSON.parse(global.localStorage.getItem(name));
          var key = name.slice(prefix.length);
          var date = stored.date || (/^\d{4}-\d{2}(-\d{2})?$/.test(key) ? key : null);
          if ((options.from || options.to) && (!date || !inRange(date, options))) continue;
          items.push({ key: key, date: date, value: stored.value, updated: stored.updated });
        }

        return items.sort(function(a, b) { return a.key < b.key ? -1 : a.key > b.key ? 1 : 0; });
      },

      create: async function(type, value, options) {
        await ensureLogin();
        var key = global.crypto.randomUUID();
        write(type, key, value, options && options.date);
        return key;
      }
    };
  }

  function showTestModeNote() {
    var document = global.document;
    if (document.querySelector(".test-mode-note")) return;
    var note = document.createElement("p");
    note.className = "test-mode-note";
    note.textContent = "Test mode: data is stored only in this browser, not in the database.";
    var bar = document.querySelector(".app-bar");
    if (bar) bar.insertAdjacentElement("afterend", note);
    else document.body.insertBefore(note, document.body.firstChild);
  }

  function create(app) {
    if (TEST_MODE) return createLocal(app);

    var documents = new Map();

    function entry(type, key) {
      var address = type + "/" + key;
      if (!documents.has(address)) {
        documents.set(address, createDocument(app, type, key));
      }

      return documents.get(address);
    }

    return {
      // A document of the type; without a key the only document of the type ("default").
      doc: function(type, key) {
        return entry(type, key === undefined ? DEFAULT_KEY : String(key)).handle;
      },

      // All documents of the type, optionally with Date in { from, to } (YYYY-MM or YYYY-MM-DD).
      // Returns [{ key, date, value, updated }] and remembers revisions for later saves.
      list: async function(type, options) {
        options = options || {};
        var response = await request(withQuery(dataUrl(app, type), { from: options.from, to: options.to }));
        if (!response.ok) {
          throw await failure(response, "Loading data");
        }

        var payload = await response.json();
        return (payload.items || []).map(function(item) {
          entry(type, item.key).state.revision = item.revision;
          return { key: item.key, date: item.date, value: documentText(item.value), updated: item.updated };
        });
      },

      // A new record of a type with key "id"; the server assigns the key and returns it. options.date is YYYY-MM-DD.
      create: async function(type, value, options) {
        var url = withQuery(dataUrl(app, type), { date: options && options.date });
        var response = await request(url, documentRequest("POST", value));
        if (!response.ok) {
          throw await failure(response, "Creating a record");
        }

        var payload = await response.json();
        entry(type, payload.key).state.revision = payload.revision;
        return payload.key;
      }
    };
  }

  global.AppRackStorage = {
    create: create,
    testMode: TEST_MODE,
    requireLogin: requireLogin,
    request: request,
    failure: failure
  };
})(window);
