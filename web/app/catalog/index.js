import {request, pending} from "../core/rpc.js";

const rpc = (name, args) => request("CATALOG." + name, {database, ...args});
let database, filter = {}, device, selection;
let busy = false;

function clearPreview() {
  pending.delete("catalog.preview");
  $("#operations").empty();
  $("#commit").prop("disabled", true);
}

function action(fn) {
  return async event => {
    event?.preventDefault();
    if (busy) return;
    busy = true;
    $("#catalog").prop("inert", true);
    const status = $("#notice").removeClass("error").text("Загрузка…");
    try {
      status.text(await fn() || "");
    } catch (error) {
      status.addClass("error").text(error.message);
    } finally {
      $("#catalog").prop("inert", false);
      busy = false;
    }
  };
}

function tree(nodes) {
  const root = $("#categories").empty();
  function entry(name, depth, args) {
    const button = $("<button>").text(name).css("padding-left", 10 + depth * 14).appendTo(root);
    button.on("click", action(async () => {
      root.children().attr("aria-pressed", false);
      button.attr("aria-pressed", true);
      filter = args;
      await list();
    }));
    return button;
  }
  function visit(node, depth) {
    entry(node.name, depth, {categoryId: node.id});
    node.children.forEach(child => visit(child, depth + 1));
    node.series.forEach(s => entry(s.name, depth + 1, {seriesId: s.id}).addClass("series"));
  }
  entry("Все изделия", 0, {}).attr("aria-pressed", true);
  nodes.forEach(node => visit(node, 0));
}

async function list(selected) {
  clearPreview();
  const cards = (await rpc("GET_DEVICES", {...filter, search: $("#query").val()})).devices;
  const root = $("#devices").empty();
  for (const card of cards) {
    const button = $("<button>").appendTo(root).data("id", card.id);
    if (card.symbol?.ugo_svg) $("<img>").attr({src: card.symbol.ugo_svg, alt: ""}).appendTo(button);
    const label = $("<span>").text(card.name).appendTo(button);
    $("<small>").text([card.manufacturer, card.model].filter(Boolean).join(" · ")).appendTo(label);
    $("<small>").text(card.parameters.map(p => p.effectiveValue).join(" / ")).appendTo(label);
    button.on("click", action(async () => show(await rpc("GET_DEVICE", {deviceId: card.id}))));
  }
  if (!cards.length) root.text("Изделий не найдено");
  show(cards.find(d => d.id === selected) || cards[0]);
}

function show(card) {
  clearPreview();
  device = card;
  $("#add, #preview").prop("disabled", !card?.id);
  $("#devices button").each(function () { $(this).attr("aria-pressed", $(this).data("id") === card?.id); });
  const form = $("#device").empty();
  $("#catalog .map, #device + .actions").prop("hidden", !card);
  if (!card) return;
  function field(label, obj, key, choices, placeholder) {
    const control = $(choices ? "<select>" : "<input>");
    if (choices) {
      control.append(new Option(placeholder || "По умолчанию", ""));
      for (const item of choices) control.append(new Option(item.caption, item.key));
    }
    control.attr("placeholder", placeholder || "").val(obj[key] ?? "").on("input", () => {
      obj[key] = control.val() === "" ? null : control.val();
      clearPreview();
      $("#preview, #add").prop("disabled", true);
      $("#notice").text("Сохраните изменения карточки");
    });
    $("<label>").text(label).append(control).appendTo(form);
  }
  for (const [key, title] of Object.entries({name:"Название", code:"Код", manufacturer:"Производитель", model:"Модель", unit:"Единица"}))
    field(title, card, key);
  for (const p of card.parameters) {
    const choices = card.enums.find(e => e.id === p.enumId)?.items;
    field([p.name, p.unit].filter(Boolean).join(", "), p, choices ? "enumKey" : "value", choices, p.effectiveValue);
  }
  if (card.template) $("<small>").text(card.template.name + " · " + card.template.codezcad).appendTo(form);
  for (const file of card.files) $("<small>").text(file.title + " · " + file.file_name).appendTo(form);
}

function basket(data) {
  selection = data;
  const table = $("#items").empty();
  const header = $("<tr>").appendTo(table);
  const columns = data.columns.filter(c => c.is_visible);
  for (const c of columns) $("<th>").text(c.caption).appendTo(header);
  $("<th>").text("Примечание").appendTo(header);
  $("<th>").appendTo(header);
  for (const item of data.items) {
    const row = $("<tr>").appendTo(table);
    const input = (cell, key, type) => $("<input>").attr({type, "aria-label": key}).val(item[key])
      .on("input", function () { item[key] = type === "number" ? this.valueAsNumber : this.value; }).appendTo(cell);
    for (const c of columns) {
      const cell = $("<td>").appendTo(row);
      if (c.column_name === "quantity") input(cell, "quantity", "number");
      else cell.text(item.cells[c.id] ?? "—");
    }
    input($("<td>").appendTo(row), "note", "text");
    $("<button>").text("×").attr("aria-label", "Убрать").on("click", () => {
      data.items.splice(data.items.indexOf(item), 1);
      basket(data);
      $("#notice").text("Нажмите «Обновить состав» для сохранения");
    }).appendTo($("<td>").appendTo(row));
  }
}

async function load(data) {
  database = data.activePath;
  filter = {};
  $("#query").val("");
  $("#database").empty().append(data.paths.map(path => new Option(path.split(/[\\/]/).pop(), path))).val(database);
  $("#adapter").empty().append(data.profiles.map(p => new Option(p, p, false, p === "electrical")));
  tree((await rpc("GET_TREE")).categories);
  await list();
  basket(await rpc("SEL_GET"));
}

export function catalog() {
  if (!database) action(async () => load(await rpc("LIST_DBS")))();
}

$("#database").on("change", action(async () => {
  try { await load(await rpc("SELECT_DB", {path: $("#database").val()})); }
  finally { $("#database").val(database); }
}));
$("#query").on("change search", action(() => list()));
$("#device").on("submit", action(async () => {
  const saved = await rpc("SAVE_DEVICE", {device});
  await list(saved.id);
  basket(await rpc("SEL_GET"));
  return "Карточка сохранена";
}));
$("#copy").on("click", () => {
  show({...structuredClone(device), id: 0, code: device.code + "_COPY"});
  $("#notice").text("Измените код и сохраните новое изделие");
});
$("#handles, #adapter").on("input", clearPreview);
$("#preview").on("click", action(async () => {
  clearPreview();
  const result = await rpc("MAP_TO_DWG", {deviceId: device.id, profileId: $("#adapter").val(),
    handles: $("#handles").val().trim().split(/[\s,;]+/)});
  pending.set("catalog.preview", result);
  for (const op of result.pendingChanges)
    $("<div>").text(op.handle + " · " + (op.block ? "Вставить " + op.block : op.key + " → " + op.value)).appendTo("#operations");
  $("#commit").prop("disabled", !result.pendingChanges.length);
  return "Ожидает записи · " + result.pendingChanges.length;
}));
$("#commit").on("click", action(async () => {
  const result = await rpc("WRITE_TO_DWG", {session: pending.get("catalog.preview").session});
  clearPreview();
  return "Записано объектов · " + result.updatedEntities;
}));

async function update(items) {
  basket(await rpc("SEL_UPDATE", {items}));
  return "Спецификация обновлена";
}
$("#apply").on("click", action(() => update(selection.items)));
$("#add").on("click", action(() => {
  const items = structuredClone(selection.items);
  const row = items.find(i => i.deviceId === device.id);
  if (row) row.quantity++;
  else items.push({deviceId: device.id, quantity: 1});
  return update(items);
}));
$("#xlsx").on("click", action(async () => {
  await update(selection.items);
  const result = await rpc("SEL_EXPORT_XLSX");
  $("<a>").attr({download:"", href:result.downloadUrl})[0].click();
  return "Отчёт сформирован";
}));
