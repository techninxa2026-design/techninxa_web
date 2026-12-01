(() => {
  "use strict";
  const inputs = document.querySelectorAll("[data-mm-cover-input]");
  for (const input of inputs) {
    const form = input.closest("form");
    if (!form) continue;
    const preview = form.querySelector("[data-mm-cover-preview]");
    const image = form.querySelector("[data-mm-cover-image]");
    const name = form.querySelector("[data-mm-cover-name]");
    const output = form.querySelector("[data-mm-cover-message]");
    let imageUrl = null;
    const clear = () => {
      if (imageUrl) URL.revokeObjectURL(imageUrl);
      imageUrl = null;
      if (preview) preview.hidden = true;
      if (image) image.removeAttribute("src");
      if (name) name.textContent = "";
      if (output) output.textContent = "";
      input.setCustomValidity("");
    };
    input.addEventListener("change", () => {
      clear();
      const file = input.files && input.files[0];
      if (!file) return;
      if (!["image/png", "image/jpeg", "image/webp"].includes(file.type)) {
        input.value = "";
        if (output) output.textContent = "Choose a JPEG, PNG or WebP image.";
        return;
      }
      if (file.size > 5 * 1024 * 1024) {
        input.value = "";
        if (output) output.textContent = "Image is too large. Choose a file under 5 MB.";
        return;
      }
      if (image && preview) {
        imageUrl = URL.createObjectURL(file);
        image.src = imageUrl;
        image.alt = "Preview of " + file.name;
        preview.hidden = false;
        if (name) name.textContent = file.name;
      }
    });
    form.addEventListener("submit", () => {
      const submit = form.querySelector('button[type="submit"]');
      if (submit && form.checkValidity()) {
        submit.disabled = true;
        submit.textContent = "Creating workspace…";
      }
    });
    window.addEventListener("pagehide", () => {
      if (imageUrl) URL.revokeObjectURL(imageUrl);
    }, { once: true });
  }
})();
