// Start: quick start tips. The whole list is one document quickstart/tips/default
// (schema: src/AppRack/Apps/Schemas/quickstart/tips.schema.json), read by the MCP tool get-quick-start-tips.
(function() {
  "use strict";

  var TIPS_TYPE = "tips";
  var TIPS_VERSION = 1;

  var tipsDoc = AppRackStorage.create("quickstart").doc(TIPS_TYPE);
  var list = document.getElementById("tips");
  var empty = document.getElementById("empty");
  var errorBox = document.getElementById("error");
  var form = document.getElementById("add-form");
  var titleInput = document.getElementById("title");
  var descriptionInput = document.getElementById("description");
  var openButton = document.getElementById("add-open-button");
  var submitButton = document.getElementById("add-submit");
  var cancelButton = document.getElementById("add-cancel");

  // Current saved state { version, tips: [{ id, title, description }] }; null until loaded.
  var state = null;
  var busy = false;
  // Tip being edited inline and the unsaved values typed into it; kept across re-renders.
  var editingId = null;
  var editDraft = null;

  function showError(message) {
    errorBox.textContent = message || "";
    errorBox.hidden = !message;
  }

  function button(label, className, ariaLabel, onClick, disabled) {
    var element = document.createElement("button");
    element.type = "button";
    element.className = "btn btn-small " + className;
    element.textContent = label;
    element.setAttribute("aria-label", ariaLabel);
    element.disabled = busy || disabled;
    element.addEventListener("click", onClick);
    return element;
  }

  function startEdit(tip) {
    editingId = tip.id;
    editDraft = { title: tip.title, description: tip.description };
    render();
    var input = list.querySelector(".tip-edit input");
    if (input) input.focus();
  }

  function cancelEdit() {
    editingId = null;
    editDraft = null;
    render();
  }

  // Inline form that replaces the tip's text while it is being edited.
  function editForm(tip) {
    var editor = document.createElement("form");
    editor.className = "tip-edit";

    var titleField = document.createElement("div");
    titleField.className = "field";
    var titleLabel = document.createElement("label");
    titleLabel.htmlFor = "edit-title";
    titleLabel.textContent = "Title";
    var titleEdit = document.createElement("input");
    titleEdit.type = "text";
    titleEdit.id = "edit-title";
    titleEdit.maxLength = 200;
    titleEdit.required = true;
    titleEdit.value = editDraft.title;
    titleEdit.addEventListener("input", function() { editDraft.title = titleEdit.value; });
    titleField.append(titleLabel, titleEdit);

    var descriptionField = document.createElement("div");
    descriptionField.className = "field";
    var descriptionLabel = document.createElement("label");
    descriptionLabel.htmlFor = "edit-description";
    descriptionLabel.textContent = "Description";
    var descriptionEdit = document.createElement("textarea");
    descriptionEdit.id = "edit-description";
    descriptionEdit.rows = 3;
    descriptionEdit.maxLength = 5000;
    descriptionEdit.value = editDraft.description;
    descriptionEdit.addEventListener("input", function() { editDraft.description = descriptionEdit.value; });
    descriptionField.append(descriptionLabel, descriptionEdit);

    var saveButton = document.createElement("button");
    saveButton.type = "submit";
    saveButton.className = "btn btn-small";
    saveButton.textContent = "Save";
    saveButton.disabled = busy;

    var actions = document.createElement("div");
    actions.className = "tip-edit-actions";
    actions.append(saveButton, button("Cancel", "btn-secondary", "Cancel editing", cancelEdit, false));

    editor.append(titleField, descriptionField, actions);
    editor.addEventListener("keydown", function(event) {
      if (event.key === "Escape") cancelEdit();
    });
    editor.addEventListener("submit", async function(event) {
      event.preventDefault();
      var title = editDraft.title.trim();
      if (!title || busy) return;

      var tips = state.tips.map(function(item) {
        return item.id === tip.id
          ? { id: item.id, title: title, description: editDraft.description.trim() }
          : item;
      });
      if (await save(withTips(tips))) cancelEdit();
    });
    return editor;
  }

  function render() {
    list.replaceChildren();
    state.tips.forEach(function(tip, index) {
      var item = document.createElement("li");
      item.className = "tip";

      if (tip.id === editingId) {
        item.classList.add("tip-editing");
        item.append(editForm(tip));
        list.append(item);
        return;
      }

      var body = document.createElement("div");
      var title = document.createElement("h3");
      title.textContent = tip.title;
      var description = document.createElement("p");
      description.textContent = tip.description;
      body.append(title, description);

      var actions = document.createElement("div");
      actions.className = "tip-actions";
      actions.append(
        button("\u2191", "btn-secondary", "Move up", function() { move(index, -1); }, index === 0),
        button("\u2193", "btn-secondary", "Move down", function() { move(index, 1); }, index === state.tips.length - 1),
        button("Edit", "btn-secondary", "Edit tip " + tip.title, function() { startEdit(tip); }, false),
        button("Delete", "btn-danger", "Delete tip " + tip.title, function() { remove(index); }, false)
      );

      item.append(body, actions);
      list.append(item);
    });

    empty.hidden = state.tips.length > 0;
    submitButton.disabled = busy;
  }

  // Saves the next state; on failure the page keeps the last saved state and shows why.
  async function save(next) {
    busy = true;
    render();
    try {
      await tipsDoc.save(JSON.stringify(next));
      state = next;
      showError("");
      return true;
    } catch (error) {
      if (!error.loginRequired) showError(error.message);
      return false;
    } finally {
      busy = false;
      render();
    }
  }

  function withTips(tips) {
    return { version: TIPS_VERSION, tips: tips };
  }

  function move(index, delta) {
    var tips = state.tips.slice();
    var moved = tips.splice(index, 1)[0];
    tips.splice(index + delta, 0, moved);
    save(withTips(tips));
  }

  function remove(index) {
    if (!window.confirm("Delete the tip \"" + state.tips[index].title + "\"?")) return;
    save(withTips(state.tips.filter(function(_, i) { return i !== index; })));
  }

  // The add form stays collapsed behind the Add tip button until it is needed.
  function setFormOpen(open) {
    form.hidden = !open;
    openButton.setAttribute("aria-expanded", String(open));
    if (open) {
      titleInput.focus();
    } else {
      form.reset();
      openButton.focus();
    }
  }

  openButton.addEventListener("click", function() { setFormOpen(form.hidden); });
  cancelButton.addEventListener("click", function() { setFormOpen(false); });

  form.addEventListener("submit", async function(event) {
    event.preventDefault();
    var title = titleInput.value.trim();
    if (!title || busy) return;

    var tip = { id: crypto.randomUUID(), title: title, description: descriptionInput.value.trim() };
    if (await save(withTips(state.tips.concat([tip])))) {
      setFormOpen(false);
    }
  });

  async function load() {
    try {
      var text = await tipsDoc.load();
      var saved = text === null ? withTips([]) : JSON.parse(text);
      if (saved.version !== TIPS_VERSION) {
        throw new Error("Unsupported data version " + saved.version + ".");
      }

      state = saved;
      render();
    } catch (error) {
      if (error.loginRequired) return;
      // Never show a read error as an empty list: adding a tip would overwrite the stored data.
      state = withTips([]);
      busy = true;
      render();
      showError("Tips cannot be loaded. " + error.message);
    }

    document.documentElement.classList.remove("login-pending");
  }

  load();
})();
