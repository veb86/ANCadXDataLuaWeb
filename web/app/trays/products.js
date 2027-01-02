import {request} from "../core/rpc.js";

import {tree} from "./tree.js";
import {attachHint, dismiss} from "./hint.js";

const rpc = (name, args) => request("catalog."+name,args);
const states = {confirmed:"Подтверждено", calculated:"По расчёту", unknown:"Не проверено", incompatible:"Несовместимо"};

function link(url, label) {
  if (!/^https:\/\//i.test(url)) return "";
  const anchor=$("<a>").attr({href:url,target:"_blank",rel:"noopener noreferrer"}).text(label);
  const title="Скопировать ссылку";
  const copy=$("<button type='button'>").attr({title,"aria-label":title}).text("⧉");
  const status=$("<span role='status'>");
  let reset;
  copy.on("click",async () => {
    clearTimeout(reset);
    try {
      await navigator.clipboard.writeText(anchor[0].href);
      status.text("Скопировано");
    } catch {
      window.prompt("Скопируйте ссылку вручную",anchor[0].href);
    }
    reset=setTimeout(()=>status.empty(),2000);
  });
  return $("<span class='product-link'>").append(anchor,copy,status);
}

const labels = {
  sheet:"Листовой",ladder:"Лестничный",wire:"Проволочный","sheet ladder":"Листовой, лестничный",
  "male-female":"Папа-мама",arm:"Плечо",bore:"Диаметр отверстия",squareHole:"Сторона квадратного отверстия",
  sideLength:"Длина боковины",inletProfiles:"Входные профили",
  bodyWidth:"Ширина вставки",bodyHeight:"Высота вставки",reduction:"Сужение",shape:"Форма",straight:"Прямой лоток",cover:"Крышка",divider:"Перегородка",connector:"Соединитель",plate:"Пластина",
  extension:"Расширитель",end_cap:"Заглушка",elbow_h45:"Горизонтальный 45°",elbow_h90:"Горизонтальный 90°",
  elbow_v_inner:"Внутренний",elbow_v_outer:"Внешний",elbow_v_up:"Подъём",elbow_v_down:"Спуск",
  adjustable_elbow:"Изменяемый угол",hinge_elbow:"Шарнирный угол",tee_h:"Т-ответвитель",
  tee_v:"Вертикальный Т",cross:"Крестовина",reducer:"Редукция",transition:"Переходник",
  fitting_cover:"Фасонная крышка",support:"Опора",bracket:"Кронштейн",hanger:"Подвес",
  fastener:"Крепёж",cable_bend_limiter:"Ограничитель изгиба",holder:"Держатель",marker:"Маркировка",
  washer:"Шайба",screw:"Винт",angle:"Угол, °",radius:"Радиус, мм",thickness:"Толщина, мм",
  perforated:"Перфорация",connectionType:"Соединение",profile:"Профиль",tail:"Вылет",wireDiameter:"Диаметр",
  meshPitch:"Шаг сетки",meshWidth:"Ячейка",width2:"Ширина выхода",rungPitch:"Шаг траверс",
  rungWidth:"Ширина траверс",rungThickness:"Толщина траверс",maxAngle:"Предельный угол",roll:"Разворот"
};

// Project the member axes returned by Lua. Only the viewing transform lives here.
function preview(item, canvas = $("#product-view")[0]) {
  canvas.hidden = false;
  const ctx = canvas.getContext("2d");
  const project = ([x,y,z]) => [x-y, (x+y)/2-z];
  const faces=[];
  for (const m of item.members) {
    const [x,y,z]=m.b.map((v,i)=>v-m.a[i]);
    const [u,v,w]=m.up;
    const side=[v*z-w*y,w*x-u*z,u*y-v*x];
    const half=side.map(n=>n*m.w/(2*Math.hypot(...side)));
    const points=[];
    const corners=m.corners || [m.a,m.b].flatMap(axis=>[-1,1].map(sign=>axis.map((n,i)=>n+sign*half[i])));
    for (const axis of corners)
      for (const top of [-1,1])
        points.push(axis.map((n,i)=>n+top*m.h*m.up[i]/2));
    for (const [idx,indices] of [[0,1,3,2],[4,5,7,6],[0,1,5,4],[2,3,7,6],[1,3,7,5],[0,2,6,4]].entries()) {
      const corners=indices.map(i=>points[i]);
      faces.push({points:corners.map(project),depth:corners.flat().reduce((a,b)=>a+b,0),
        fill:["#6496a7","#6496a7","#368198","#368198","#a6d6df","#a6d6df"][idx]});
    }
  }
  const points=faces.flatMap(f=>f.points);
  const xs=points.map(p=>p[0]), ys=points.map(p=>p[1]);
  const left=Math.min(...xs), top=Math.min(...ys);
  const dx=Math.max(...xs)-left, dy=Math.max(...ys)-top;
  const scale=Math.min(380/Math.max(1,dx),160/Math.max(1,dy));
  ctx.clearRect(0,0,canvas.width,canvas.height);
  ctx.strokeStyle="#145069";
  ctx.lineWidth=0.6;
  for (const face of faces.sort((a,b)=>a.depth-b.depth)) {
    ctx.beginPath();
    for (const [x,y] of face.points)
      ctx.lineTo(210+(x-left-dx/2)*scale,95+(y-top-dy/2)*scale);
    ctx.closePath();
    ctx.fillStyle=face.fill;
    ctx.fill();
    ctx.stroke();
  }
}
export function products(action, operation, build, endpoint) {
  let card;
  const filters=$("#product-search");
  const details=$("#product-detail");
  const manufacturer=$("#manufacturer");
  const panel=$("#product-panel");


  async function show(uid) {
    dismiss();
    const d=await rpc("product",{uid});
    const {accessories}=await rpc("accessories",{uid});
    card=d;
    details.scrollTop(0).empty().append($("<h3>").text(d.uid+" · "+(d.name || "Наименование не проверено")),
      $("<p>").text([d.series,d.category,d.deviceType,d.material,d.coating].filter(Boolean).join(" · ")),
      $("<p>").text("Ш × В × Д, мм · "+[d.width,d.height,d.length].map(n=>n??"не проверено").join(" × ")),
      link(d.source,"Источник ↗"));
    if (d.description) details.append($("<p>").text(d.description));
    if (/^https:\/\//i.test(d.image)) details.append($("<img>").attr({src:d.image,alt:d.article,referrerpolicy:"no-referrer"}));
    if (!d.verified) details.prepend('<strong class="unverified">Характеристики не проверены</strong>');
    const list=$("<dl>").appendTo(details);
    for (const key of ["angle","radius","thickness","perforated"])
      if (d[key]!=null) list.append($("<dt>").text(labels[key]),$("<dd>").text(key==="perforated"?(d[key]?"Да":"Нет"):d[key]));
    for (const p of d.parameters)
      list.append($("<dt>").text(labels[p.key] || p.key),$("<dd>").text((labels[p.value] || p.value)+" "+p.unit+(p.verified?"":" · не проверено")).toggleClass("unverified",!p.verified));
    for (const rating of d.ratings || [])
      for (const key of ["current","voltage","poles","breakingCapacity","tripCurve","mounting"])
        if (rating[key]!=null) list.append($("<dt>").text(key),$("<dd>").text(rating[key]+(rating.verified?"":" · Не проверено")).toggleClass("unverified",!rating.verified));
    for (const g of d.geometry) details.append(link(g.filePath,"Модель "+g.format+(g.verified?"":" · не проверено")+" ↗"));
    for (const [title,lines] of [["Аксессуары",accessories],["Комплектность",d.bom]]) {
      details.append($("<h4>").text(title));
      if (!lines.length) details.append("Нет подтверждённых сведений");
      for (const row of lines) {
        const target=row.target || row.component;
        const note=row.target ? states[row.status] :
          row.quantity+" × "+(row.included?"в комплекте":"для монтажа")+(row.verified?"":" · не проверено");
        const button=$("<button>").text(target).on("click",action(()=>show(target)));
        const related=$("<div class='related'>").append(button).appendTo(details);
        if (row.target) {
          const caption=[labels[row.generator],row.name].filter(Boolean).join(" · ") || "Наименование не проверено";
          button.addClass("accessory").append($("<span>").text(caption));
          attachHint(button,row,caption,preview,d);
          const enabled=row.active && row.verified && row.generator;
          for (const [mode,icon,title] of [["pick","＋","Добавить в DWG"],["next","↪","Продолжить с выделенного"]]) {
            const next=mode==="next";
            $("<button type='button' class='place-accessory'>").text(icon)
              .attr({title,"aria-label":title+" · "+target})
              .toggleClass("accessory-next",!!enabled && next)
              .prop("disabled",!enabled || (next ? !endpoint()?.point?.uid : !!row.requiresInlet))
              .on("click",action(()=>place(mode,row))).appendTo(related);
          }
        }
        related.append(
          $("<span>").text(" "+note+" ").toggleClass("unverified",row.target?row.status!=="confirmed":!row.verified),
          link(row.source,"↗"));
      }
    }
    $("#product-view").prop("hidden",true);
    $("#product-tools").prop("hidden",!d.active || !d.verified || !d.generator);
    const wire=d.family==="F5" || d.parameters.some(p=>p.key==="profile" && p.verified && p.value==="wire");
    $("#product-wire").prop("hidden",!wire || d.generator!=="straight");
    $("#product-wall").val("").closest("label").prop("hidden",d.generator!=="extension" || !!d.thickness);
    const modes=[...new Set(d.joints.filter(r=>r.verified).map(r=>r.connection))];
    $("#product-connection").empty().append(new Option("По карточке",""),
      ...modes.map(m=>new Option(labels[m] || m,m))).closest("label").prop("hidden",!modes.length);
    if (d.joints.length) {
      details.append("<h4>Расход на стык одинаковых секций</h4>");
      for (const r of d.joints)
        $("<div>").text((labels[r.connection] || r.connection)+" · "+r.quantity+" × "+r.component+(r.verified?" ":" · Не проверено "))
          .toggleClass("unverified",!r.verified).append(link(r.source,"↗")).appendTo(details);
    }
    if (d.forming.length) details.append("<h4>Расход при формировании</h4>");
    for (const r of d.forming) {
      const label=$("#product-form option").filter((_,option)=>option.value===r.form).text();
      $("<div>").text((label||r.form)+" · "+r.quantity+" × "+r.component+(r.verified?" ":" · Не проверено "))
        .toggleClass("unverified",!r.verified).append(link(r.source,"↗")).appendTo(details);
    }
    $("#product-form").val("");
    $("#product-angle").closest("label").prop("hidden",!["adjustable_elbow","hinge_elbow"].includes(d.generator) && !wire);
    $("#product-inlet").closest("label").prop("hidden",!d.parameters.some(p=>p.key==="reduction"));
    $("#mount-height").closest("label").prop("hidden",d.generator!=="fitting_cover" || !!d.height);
    $("#product-results .articles button").each(function () {
      $(this).attr("aria-pressed",$(this).data("uid")===d.uid);
    });
    const adapter=d.parameters.some(p=>p.key==="inletProfiles");
    if (adapter) details.append("<p>Для переходника сначала постройте подходящий входной лоток.</p>");
    $("#product-pick").prop("disabled",adapter);
    $("#product-preview").prop("disabled",adapter && !endpoint()?.point?.uid);
    $("#product-next").prop("disabled",!endpoint()?.point?.uid);
  }

  async function search() {
    const args=Object.fromEntries(new FormData(filters[0]));
    args.ratings={};
    for (const key of ["current","voltage","poles"]) {
      if (args[key]) args.ratings[key]=Number(args[key]);
      delete args[key];
    }
    details.empty();
    $("#product-tools,#product-view").prop("hidden",true);
    await tree(args,rpc,action,show);
  }

  async function changeCatalog() {
    const fields=await rpc("filters",{manufacturer:manufacturer.val()});
    filters.find("input").val("");
    const electrical=manufacturer.find(":selected").data("kind")==="equipment";
    $("#product-filters").prop("open",electrical);
    filters.find("datalist").remove();
    for (const [key,values] of Object.entries(fields)) {
      const id="options-"+key;
      filters.find("[name="+key+"]").attr("list",id);
      $("<datalist>").attr("id",id).append(values.map(v=>new Option(v,v))).appendTo(filters);
    }
    filters.find("[name=current],[name=voltage],[name=poles]").closest("label").prop("hidden",!electrical);
    $("#product-generator").val("").closest("label").prop("hidden",electrical);
    await search();
  }

  async function open() {
    if (panel.prop("hidden")) return;
    const {catalogs}=await rpc("catalogs");
    manufacturer.empty().append(catalogs.map(c=>$(new Option(c.name+" · "+c.version,c.code)).data("kind",c.kind)[0]));
    const groups=await rpc("generators");
    $("#product-generator").empty().append(new Option("Все",""),
      ...[...groups.linear,...groups.fittings,...groups.mounting].map(g=>new Option(labels[g]||g,g)));
    if (catalogs.length) await changeCatalog();
    else throw Error("Нет подключённых каталогов");
  }
  async function place(mode, accessory) {
    dismiss();
    const continuation=mode==="next" || (!accessory && card.parameters.some(p=>p.key==="inletProfiles"));
    const options={};
    if (accessory) {
      // The visible form belongs to the tray, not the accessory.
      const d=await rpc("product",{uid:accessory.target});
      if (!d.active || !d.verified || !d.generator) throw Error("Изделие недоступно");
      const inputs=[];
      if (["adjustable_elbow","hinge_elbow"].includes(d.generator)) inputs.push(["angle","Угол сгиба, °","45"]);
      if (d.generator==="extension" && !d.thickness) inputs.push(["wallThickness","Толщина стенки по проекту, мм"]);
      if (d.generator==="fitting_cover" && !d.height) inputs.push(["mountHeight","Высота под крышкой, мм"]);
      if (!continuation && d.parameters.some(p=>p.key==="reduction")) inputs.push(["inlet","Ширина входа, мм"]);
      for (const [key,label,value=""] of inputs) {
        const input=window.prompt(label,value);
        if (input===null) return;
        options[key]=Number(input.replace(",","."));
        if (!input.trim() || !Number.isFinite(options[key])) throw Error(label);
      }
    } else {
      const form=$("#product-form").val();
      Object.assign(options,{connection:$("#product-connection").val()||undefined,
        angle:Number($("#product-angle").val()),form:form || undefined,
        radius:Number($("#product-radius").val()),cut:form==="trim"?Number($("#product-cut").val()):undefined,
        wallThickness:Number($("#product-wall").val()),inlet:Number($("#product-inlet").val()),mountHeight:Number($("#mount-height").val())});
    }
    const start=continuation ? endpoint() : mode==="preview" ? {point:{origin:[0,0,0]}} :
      await operation("pick_point",{});
    const batch=await request("trays.plan",{...start,...options,uid:accessory?.target || card.uid,
      layer:$("#tray-layer").val(),previewOnly:mode==="preview",continue:continuation});
    if (!accessory) preview(batch.items[0]);
    if (mode==="preview") return "Портов · "+batch.items[0].ports.length;
    return build(batch,mode==="next");
  }

  filters.on("submit",e=>{e.preventDefault();action(()=>search())();});
  manufacturer.on("change",action(changeCatalog));
  for (const mode of ["preview","pick","next"])
    $("#product-"+mode).on("click",action(()=>place(mode)));
  return open;
}
