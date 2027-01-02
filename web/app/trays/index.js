import {request} from "../core/rpc.js";
import "./style.css";
import {products} from "./products.js";

import {followSelection, highlightRows} from "../shared/selection.js";

let follower;
export function followTrays() {
  follower = followSelection(() => report, matches => highlightRows(grid, matches));
  return () => {
    follower.stop();
    follower = null;
  };
}

let database, cards, preview, last, report, grid, busy, handles, all;

function action(fn) {
  return async () => {
    if (busy) return;
    busy = true;
    $("#trays").prop("inert", true);
    const message = $("#tray-message").removeClass("error").text("Выполняется…");
    try {
      message.text(await fn() || "");
    } catch (error) {
      message.addClass("error").text(error.message);
    } finally {
      busy = false;
      $("#trays").prop("inert", false);
    }
  };
}

function clearPlan() {
  preview = null;
  $("#tray-preview").prop("hidden", true);
  $("#tray-build").prop("disabled", true);
}

function filter() {
  const series = $("#tray-series").empty();
  const groups = new Map();
  for (const card of cards) {
    if (["type","size","coat"].some(k => $("#tray-"+k).val() && $("#tray-"+k).val() !== card[k])) continue;
    if (!groups.has(card.type)) groups.set(card.type, $("<optgroup>").attr("label",card.type).appendTo(series));
    groups.get(card.type).append(new Option(card.title,card.code));
  }
  $("#tray-read").prop("disabled", !series.val());
  clearPlan();
}

async function load() {
  cards = [];
  filter();
  const {paths,activePath} = await request("catalog.list_dbs",{keys:true});
  database = activePath;
  $("#tray-db").empty().append(paths.map(p => new Option(p.split(/[\\/]/).pop(),p,false,p === database)));
  const root = (await request("catalog.get_tree",{database})).categories.find(c => c.code === "KNS");
  if (!root) throw Error("В базе нет раздела КНС");
  const {devices} = await request("catalog.get_devices",{database, categoryId:root.id});
  for (const d of devices) {
    const p = Object.fromEntries(d.parameters.map(f => [f.code,f.value ?? f.effectiveValue]));
    if (p.TRAY_GEN_TYPE !== "straight") continue;
    const group = root.children.find(c => c.id === d.categoryId);
    const name = group?.series.find(s => s.id === d.seriesId)?.name || p.TRAY_SERIES;
    cards.push({code:d.code, type:group?.name || p.TRAY_TYPE, size:p.TRAY_SIZE, coat:p.TRAY_COAT,
      title:[d.manufacturer,name,p.TRAY_SIZE,p.TRAY_COAT].join(" · ")});
  }
  for (const k of ["type","size","coat"]) {
    $("#tray-"+k).empty().append(new Option("Все",""), ...Array.from(new Set(cards.map(c => c[k])), v => new Option(v,v)));
  }
  filter();
  grid?.redraw(true);
}

async function operation(name,args) {
  const operation = crypto.randomUUID();
  for (;;) {
    try { return await request("trays."+name,{database,operation,...args}); }
    catch (error) {
      if (error.message !== "RPC_TIMEOUT") throw error;
      name = "result";
    }
  }
}

function plan(args = {}) {
  return request("trays.plan", {database,code:$("#tray-series").val(), layer:$("#tray-layer").val(),
    step:Number($("#tray-step").val()), offset:Number($("#tray-offset").val()), edge:$("#tray-edge").val()==="1", ...args});
}

async function specification() {
  $("#tray-export").prop("disabled", true);
  report = await request("XDW_SYNC_FROM_DWG",{profile:"trays", handles:all ? undefined : handles, reserve:Number($("#tray-reserve").val())});
  const table = report.ui.tables[0];
  grid?.destroy();
  grid = new Tabulator("#tray-grid",{layout:"fitColumns", data:table.rows,
    columns:table.columns.map(c => ({...c, formatter:"plaintext", minWidth:130})), placeholder:"Нет элементов КНС"});
  grid.on("tableBuilt", () => follower?.refresh());
  $("#tray-export").prop("disabled", !table.rows.length);
  $("#tray-all").text(handles && all ? "Текущая трасса" : "Весь чертёж");
  return "Спецификация · " + (!all && handles ? "текущая трасса" : "весь чертёж");
}

async function build(batch, append) {
  const result = await operation("build_batch",{document:batch.document,planId:batch.planId,items:batch.planId?undefined:batch.items});
  clearPlan();
  all = false;
  handles = [...(append ? handles || [] : []), ...result.items.map(i => i.handle)];
  const end = result.items.filter(i => i.ports.length).at(-1);
  if (end || !append) last = end && {document:result.document,ports:end.ports};
  $("#tray-port").empty().prop("hidden", !last || last.ports.length < 2)
    .append(last?.ports.map((_,i) => new Option(["Прямо","Влево","Вправо"][i],i)) || []);
  $("#product-next,.accessory-next").prop("disabled", !last?.ports[0]?.uid);
  await specification();
  return "Построено · " + result.items.length + " шт";
}

$("#tray-db").on("change",action(async () => {
  await request("catalog.select_db",{keys:true,path:$("#tray-db").val()});
  return load();
}));
$("#tray-type,#tray-size,#tray-coat").on("change",filter);
$("#tray-options,#tray-layer").on("input change",clearPlan);
$("#tray-read").on("click",action(async () => {
  clearPlan();
  preview = await plan();
  const body = $("#tray-preview tbody").empty();
  for (const [name,n] of Object.entries(preview.counts))
    $("<tr>").append($("<td>").text(name),$("<td>").text(n)).appendTo(body);
  $("#tray-preview").prop("hidden",false);
  $("#tray-build").prop("disabled",false);
  return "Предпросмотр · " + preview.items.length + " шт";
}));
$("#tray-build").on("click",action(() => build(preview,false)));
$("#tray-reserve").on("change",action(specification));
$("#tray-all").on("click",action(() => { all = !all || !handles; return specification(); }));
$("#tray-export").on("click",action(async () => {
  const result = await request("XDW_EXPORT_XLSX",{profile:"trays",sheet:"trays",session:report.session});
  $("<a>").attr({download:"",href:result.downloadUrl})[0].click();
  return "Ведомость готова";
}));
const openCatalog = products(action,operation,build,()=>last && {document:last.document,portIndex:Number($("#tray-port").val()),point:last.ports[$("#tray-port").val()]});

export const trays = action(async () => {
  grid?.redraw(true);
  if ($("#product-panel").prop("hidden")) return load();
  if (!$("#product-results").children().length) await openCatalog();
});

$("#product-toggle,#route-toggle").on("click",function () {
  const route = this.id === "route-toggle";
  $(this).attr("aria-pressed",true).siblings().attr("aria-pressed",false);
  $("#product-panel").prop("hidden",route);
  $("#route-panel").prop("hidden",!route);
  trays();
});
