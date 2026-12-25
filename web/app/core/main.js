import "../electrical/drawing.js";
import {catalog} from "../catalog/index.js";
import {designer} from "../panel-designer/index.js";

designer();
$("nav button").on("click", function () {
  $("nav button").attr("aria-pressed", false);
  $(this).attr("aria-pressed", true);
  $("main").prop("hidden", true);
  $("#" + this.dataset.page).prop("hidden", false);
  $(".drawing-action").toggle(this.dataset.page === "drawing");
  if (this.dataset.page === "catalog") catalog();
  if (this.dataset.page === "drawing") window.dispatchEvent(new Event("resize"));
});
