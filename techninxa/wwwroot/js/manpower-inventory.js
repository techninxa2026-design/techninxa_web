(() => {
  document.querySelectorAll("[data-mi-upload]").forEach((wrapper) => {
    const input = wrapper.querySelector("[data-mi-preview]");
    const preview = wrapper.querySelector(".mi-upload-preview");
    if (!input || !preview) return;

    let objectUrl;
    input.addEventListener("change", () => {
      const file = input.files && input.files[0];
      if (!file) return;
      if (!file.type.startsWith("image/")) return;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
      objectUrl = URL.createObjectURL(file);
      preview.replaceChildren();
      const image = document.createElement("img");
      image.alt = "Selected image preview";
      image.src = objectUrl;
      preview.append(image);
    });
  });

  document.querySelectorAll("form[data-mi-confirm]").forEach((form) => {
    form.addEventListener("submit", (event) => {
      const prompt = form.getAttribute("data-mi-confirm");
      if (prompt && !window.confirm(prompt)) event.preventDefault();
    });
  });
})();
