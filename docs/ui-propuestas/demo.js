const demoDay = "2026-11-23";
const variant = document.body.dataset.concept;
const app = document.querySelector("#app");
const dialog = document.querySelector("#modal");
const toast = document.querySelector("#toast");
const concepts = {
  agenda: ["Agenda diaria", "Consulta horarios, salas y actividades de la jornada.", "calendar3"],
  week: ["Planificación semanal", "Compara jornadas y elige dónde reprogramar actividades.", "calendar-week"],
  desk: ["Mesa de gestión", "Busca actividades, resuelve pendientes y aplica cambios en bloque.", "list-task"],
};
const glyphs = { calendar3:0xf214, "calendar-week":0xf1f3, "calendar-event":0xf1e8, "calendar2-range":0xf207, "grid-3x3-gap":0xf3f9, "list-task":0xf477, "door-open":0xf308, "clock-history":0xf292, "plus-lg":0xf64d, "chevron-left":0xf284, "chevron-right":0xf285, "chevron-down":0xf282, search:0xf52a, "calendar2-check":0xf1f8, "check2-circle":0xf270, "geo-alt":0xf3e8, "moon-stars":0xf496, sun:0xf5a2, "x-lg":0xf659, "x-circle":0xf623, save:0xf525, pencil:0xf4cb, trash:0xf5de, "pause-circle":0xf4c2, "play-circle":0xf4f3, eye:0xf341, "arrow-left":0xf12f, "arrow-repeat":0xf130, "exclamation-triangle":0xf33b, "info-circle":0xf431, building:0xf1dd, sliders:0xf56b, "check2-square":0xf271, "journal-text":0xf444, inbox:0xf42d };
const icon = name => `<i class="bi bi-${name}" aria-hidden="true">&#${glyphs[name]};</i>`;
const esc = value => String(value ?? "").replace(/[&<>"']/g, char => ({ "&":"&amp;", "<":"&lt;", ">":"&gt;", '"':"&quot;", "'":"&#39;" })[char]);
const normalized = value => String(value).toLowerCase().normalize("NFD").replace(/\p{Diacritic}/gu, "");
const includes = (value, search) => normalized(value).includes(normalized(search));
const dateObject = date => new Date(date + "T12:00:00Z");
const addDays = (date, offset) => {
  const result = dateObject(date);
  result.setUTCDate(result.getUTCDate() + offset);
  return result.toISOString().slice(0, 10);
};
const dateFormat = (date, options) => dateObject(date).toLocaleDateString("es-CL", { timeZone:"UTC", ...options });
const fullDate = date => dateFormat(date, { weekday:"long", day:"numeric", month:"long" });
const shortDate = date => dateFormat(date, { day:"numeric", month:"short" });
const weekStart = date => addDays(date, -((dateObject(date).getUTCDay() + 6) % 7));
const baseRooms = [
  { name:"Aula A-101", sector:"Central", feature:"Proyector · pizarra" },
  { name:"Aula A-204", sector:"Central", feature:"Proyector · accesible" },
  { name:"Sala B-205", sector:"Central", feature:"Pantalla · pizarra" },
  { name:"Auditorio Norte", sector:"Central", feature:"Audio · accesible" },
  { name:"Lab. L-304", sector:"Tecnoaulas", feature:"Computadores · proyector" },
  { name:"Lab. L-305", sector:"Tecnoaulas", feature:"Computadores · accesible" },
  { name:"Cancha 1", sector:"Deportivo", feature:"Espacio abierto" },
  { name:"Sala G-102", sector:"Génesis", feature:"Pantalla · pizarra" },
];
let rooms = baseRooms;
const types = { Docente:["Cátedra","Ayudantía","Laboratorio","Evaluación"], "No docente":["Reunión","Taller","Charla","Evento","Préstamo"] };
const courses = ["MAT101 · Cálculo I","EST210 · Estadística Aplicada","INF204 · Ciencia de Datos","ECO220 · Economía II","ADM110 · Fundamentos de Gestión","FIN301 · Finanzas Corporativas"];
const people = ["Isabel Rojas","Nicolás Vera","Camila Fuentes","Martín Lagos","Paula Soto","Elena Mora","Equipo de Docencia","Bienestar Estudiantil"];
const periods = ["2026 · Segundo semestre","2027 · Primer semestre","2027 · Segundo semestre"];
const schools = ["Pregrado","Postgrado"];
const modules = ["Módulo 1 · 08:00–09:30","Módulo 2 · 09:40–11:10","Módulo 3 · 11:20–12:50","Módulo 4 · 13:30–15:00","Módulo 5 · 15:10–16:40"];
const seed = [
  [0,"08:30","10:00","Cálculo I","Cátedra",0,0,0,true],
  [0,"09:40","11:10","Estadística Aplicada","Ayudantía",2,1,1,true],
  [0,"10:30","11:30","Inducción de ayudantes","Taller",3,7,null,true],
  [0,"11:20","12:50","Ciencia de Datos","Laboratorio",4,2,2,true],
  [0,"13:30","15:00","Economía II","Evaluación",null,3,3,false],
  [0,"15:10","16:40","Comité de Docencia","Reunión",1,6,null,false],
  [0,"16:50","18:20","Taller de orientación","Taller",3,7,null,true,true],
  [1,"08:00","09:30","Fundamentos de Gestión","Cátedra",0,4,4,true],
  [1,"10:00","11:00","Coordinación de salas","Reunión",1,6,null,true],
  [1,"14:00","15:30","Finanzas Corporativas","Cátedra",2,5,5,true],
  [2,"09:40","11:10","Estadística Aplicada","Cátedra",2,1,1,true],
  [2,"11:20","12:50","Taller de programación","Laboratorio",5,2,2,true],
  [2,"15:00","16:00","Encuentro estudiantil","Evento",6,7,null,true],
  [3,"08:30","10:00","Cálculo I","Cátedra",0,0,0,true],
  [3,"11:20","12:50","Práctica de Economía","Ayudantía",null,3,3,false],
  [4,"09:00","10:30","Seminario de gestión","Charla",3,4,null,true],
  [4,"11:20","12:50","Finanzas Corporativas","Evaluación",7,5,5,true],
  [5,"10:00","11:30","Jornada de bienvenida","Evento",6,7,null,true],
];
const initialRecords = seed.map(([offset,start,end,title,type,room,person,course,published,paused], index) => ({
  id:4101 + index, date:addDays(demoDay, offset), start, end, title, type,
  rooms:room === null ? [] : [rooms[room].name], person:people[person], course:courses[course] ?? "",
  category:course === null ? "No docente" : "Docente", section:course === null ? "" : "1",
  school:course === null ? "" : schools[0], period:periods[0], module:"", loan:"", published, paused:!!paused,
  description:course === null ? "Actividad de coordinación y apoyo a la comunidad universitaria." : "Actividad académica programada para la sección indicada.",
  allowed:{ edit:true, rooms:true, pause:true, remove:true },
}));
let records = [...initialRecords];
let nextId = 4101 + seed.length;
const initialJournal = [
  { id:4101, time:"20 nov, 10:42", action:"Edición", detail:"Horario actualizado a 08:30–10:00.", record:{...initialRecords[0]} },
  { id:4105, time:"20 nov, 09:18", action:"Creación", detail:"Actividad creada sin sala.", record:{...initialRecords[4]} },
];
let journal = [...initialJournal];
const state = { view:"main", date:demoDay, category:"", sector:"", room:"", query:"", status:"", sort:"start", reversed:false, selected:new Set(), hour:"08:30", until:"10:00", auditQuery:"", auditAction:"", scenario:"demo", page:1, block:"", weekFocus:false };
let modalState = null;
let toastTimer;
let comboState;
let dialogTrigger;

const field = (id,label,type,value="",attrs="") => `<div class="form-floating"><input class="form-control" id="${id}" type="${type}" value="${esc(value)}" placeholder="${esc(label)}" ${attrs}><label for="${id}">${esc(label)}</label></div>`;
const checkbox = (id,label,checked=false,attrs="") => `<label class="check-label"><input type="checkbox" id="${id}" ${checked?"checked":""} ${attrs}>${esc(label)}</label>`;
const btn = (label, symbol, action, kind = "clear", attrs = "") => `<button type="button" class="btn btn-${kind}" data-action="${action}" ${attrs}>${icon(symbol)}${esc(label)}</button>`;
const iconBtn = (label,symbol,action,attrs="") => `<button type="button" class="icon-btn" data-action="${action}" title="${esc(label)}" aria-label="${esc(label)}" ${attrs}>${icon(symbol)}</button>`;
const badge = (label,kind="") => `<span class="badge ${kind}">${esc(label)}</span>`;
const combo = (id,label,options,value="",placeholder="Seleccionar",plain=false) => `<div class="ng-select-container-custom"><label class="${plain?"visually-hidden":"floating-label"}" for="${id}">${esc(label)}</label><div class="ng-select-custom ${plain?"ng-select-custom-plain":""}"><input id="${id}" value="${esc(value)}" placeholder="${esc(placeholder)}" autocomplete="off" role="combobox" aria-expanded="false" aria-haspopup="listbox" aria-autocomplete="list" data-options="${esc(JSON.stringify(options))}" data-value="${esc(value)}"><button class="combo-toggle" type="button" aria-label="${esc(label)}: mostrar opciones" data-action="combo" data-id="${id}">${icon("chevron-down")}</button></div></div>`;
const roomNames = row => row.rooms.join(", ") || "Sin sala";
const statusBadge = row => row.paused ? badge("Suspendida","amber") : row.published ? badge("Publicada","green") : badge("Sin publicar");
const categoryBadge = row => badge(row.category, row.category === "Docente" ? "" : "violet");
const sectorOf = name => rooms.find(room => room.name === name)?.sector;
const sectors = () => [...new Set(rooms.map(room => room.sector))];
const matchingRooms = sector => rooms.filter(room => !sector || room.sector === sector);
const notice = (message,error=false) => {
  if (error && dialog.open) {
    const body = dialog.querySelector(".modal-body");
    body.querySelector("[data-modal-error]")?.remove();
    body.insertAdjacentHTML("afterbegin",`<p class="feedback error" role="alert" data-modal-error>${esc(message)}</p>`);
    dialog.scrollTo({top:0});
    return;
  }
  clearTimeout(toastTimer);
  toast.toggleAttribute("data-error", error);
  toast.textContent = message;
  toastTimer = setTimeout(() => { toast.textContent = ""; }, 3000);
};
const current = id => records.find(row => row.id === Number(id));
const formBack = () => btn("Cancelar","x-circle","close");
const empty = message => `<p class="empty">${esc(message)}</p>`;
const byTime = (a,b) => a.date.localeCompare(b.date) || a.start.localeCompare(b.start) || a.id - b.id;
const filterMatches = row =>
  (!state.category || row.category === state.category) &&
  (!state.sector || row.rooms.some(name => sectorOf(name) === state.sector)) &&
  (!state.room || row.rooms.includes(state.room)) &&
  (!state.query || includes([row.id,row.title,row.type,row.person,row.course,...row.rooms].join(" "),state.query));
const statusMatches = row => ({
  "":true, missing:!row.paused && !row.rooms.length, unpublished:!row.paused && !row.published, paused:row.paused,
})[state.status];
const dayRecords = (date, filtered=false) => records.filter(row => row.date === date && (!filtered || filterMatches(row))).sort(byTime);
const overlaps = (a,b) => a.start < b.end && b.start < a.end;
function conflict(candidate, pool) {
  if (candidate.paused) return undefined;
  return pool.find(row => row.id !== candidate.id && row.date === candidate.date && !row.paused &&
    overlaps(candidate,row) && candidate.rooms.some(name => row.rooms.includes(name)));
}
function log(action, row, detail, before=null) {
  const time = new Intl.DateTimeFormat("es-CL", { day:"numeric", month:"short", hour:"2-digit", minute:"2-digit" }).format(new Date());
  journal.unshift({ id:row.id, action, detail, time, record:{...row}, before });
}
function panelHead(title,extra="") {
  return `<div class="panel-head"><h2>${title}</h2>${extra}</div>`;
}
function paginate(rows,size,page=state.page) {
  const pages = Math.max(1,Math.ceil(rows.length/size));
  const number = Math.min(page,pages);
  const offset = (number-1)*size;
  return { rows:rows.slice(offset,offset+size), total:rows.length, pages, number, from:offset+1, to:Math.min(offset+size,rows.length) };
}
function pager({total,pages,number,from,to}, action="page") {
  if (pages===1) return "";
  return `<nav class="pager" aria-label="Paginación de resultados"><span>${from}–${to} de ${total}</span><div class="actions">
    ${iconBtn("Página anterior","chevron-left",action,`data-page="${number-1}" ${number===1?"disabled":""}`)}
    <span>Página ${number} de ${pages}</span>
    ${iconBtn("Página siguiente","chevron-right",action,`data-page="${number+1}" ${number===pages?"disabled":""}`)}</div></nav>`;
}
function nav(name,label,symbol) {
  return `<button type="button" class="nav-link" data-action="view" data-view="${name}" ${state.view===name?'aria-current="page"':""}>${icon(symbol)}<span>${label}</span></button>`;
}
function renderShell() {
  const [name, , symbol] = concepts[variant];
  const dark = document.documentElement.dataset.theme === "dark";
  app.innerHTML = `<header class="top"><a class="brand" href="index.html"><img src="fen.svg" alt="FEN Universidad de Chile"><span>SAD<strong>Actividades</strong></span></a>
    <div class="top-end"><span class="demo-tag">Datos ficticios</span><button class="icon-btn" id="theme" data-action="theme" aria-label="Tema oscuro" aria-pressed="${dark}" title="Cambiar tema">${icon(dark?"sun":"moon-stars")}</button><span class="avatar" aria-hidden="true">AM</span><span class="who">Administración</span></div></header>
    <div class="shell ${variant}"><aside class="sidebar"><nav aria-label="Módulo de Actividades">
      <div class="side-group"><p class="nav-label">Actividades</p>${nav("main",name,symbol)}${nav("rooms","Salas y recursos","door-open")}${nav("audit","Auditoría","clock-history")}</div>
    </nav><div class="sidebar-foot"><button type="button" class="nav-link" data-action="scenario">${icon("sliders")}<span>Datos de prueba</span></button><a class="nav-link" href="index.html">${icon("grid-3x3-gap")}<span>Comparar propuestas</span></a></div></aside>
    <main class="workspace" id="workspace"></main></div>`;
  renderWorkspace();
}
function renderWorkspace() {
  const name = state.view === "rooms" ? "Salas y recursos" : state.view === "audit" ? "Auditoría de actividades" : concepts[variant][0];
  const subtitle = state.view === "rooms" ? "Consulta ocupación y disponibilidad por fecha y bloque horario." : state.view === "audit" ? "Revisa el historial de cambios y el detalle de cada movimiento." : concepts[variant][1];
  const headerActions = state.view === "main"
    ? btn("Reprogramar día","calendar2-range","move") + btn("Nueva actividad","plus-lg","new","create")
    : btn("Volver a " + concepts[variant][0],"arrow-left","back");
  document.querySelector("#workspace").innerHTML = `<header class="page-header"><div><p class="eyebrow">Módulo de Actividades</p><h1 class="page-title">${name}</h1><p class="page-subtitle">${subtitle}</p></div><div class="heading-tools">${headerActions}</div></header>
  ${state.scenario!=="demo"?`<div class="sample-bar"><span>${icon("info-circle")} <strong>${state.scenario==="sample"?"Jornada de carga":"Archivo importado"}</strong> · ${records.length} actividades en el escenario</span><button class="link-btn" data-action="scenario">Cambiar datos</button></div>`:""}
  ${state.view === "audit" ? auditToolbar() : toolbar()}<div id="results"></div>`;
  renderResults();
}
function toolbar() {
  const main = state.view === "main";
  const weekly = main && variant === "week" && !state.weekFocus;
  const start = weekStart(state.date);
  const end = addDays(start,6);
  const dateText = weekly ? `${shortDate(start)} al ${shortDate(end)}` : fullDate(state.date);
  return `<section class="panel toolbar" aria-label="Filtros"><div class="toolbar-top"><div class="day-nav">
  ${iconBtn(weekly?"Semana anterior":"Día anterior","chevron-left","shift",'data-dir="-1"')}${iconBtn(weekly?"Semana siguiente":"Día siguiente","chevron-right","shift",'data-dir="1"')}
  <strong class="date-label">${dateText}</strong>${btn("Hoy (demo)","calendar3","today")}</div>
  ${main && weekly ? `<span class="muted">Día seleccionado: <strong>${fullDate(state.date)}</strong></span>` : ""}</div>
  <div class="filters">${field("filter-date","Fecha","date",state.date)}
  ${main ? combo("filter-category","Categoría",["","Docente","No docente"],state.category,"Todas") : field("filter-hour","Desde","time",state.hour)}
  ${combo("filter-sector","Sector",["",...sectors()],state.sector,"Todos")}
  ${main ? combo("filter-room","Ubicación",["",...matchingRooms(state.sector).map(room=>room.name)],state.room,"Todas") : field("filter-until","Hasta","time",state.until)}
  ${field("filter-query",main?"Buscar actividad":"Buscar sala","search",state.query)}
  ${btn("Limpiar","x-circle","clear")}</div></section>`;
}
function auditToolbar() {
  return `<section class="panel toolbar" aria-label="Filtros de auditoría"><div class="form-grid three">${field("audit-query","Buscar folio o actividad","search",state.auditQuery)}
  ${combo("audit-action","Movimiento",["","Creación","Edición","Salas","Suspensión","Reactivación","Eliminación","Reprogramación"],state.auditAction,"Todos")}${btn("Limpiar","x-circle","clear-audit")}</div></section>`;
}
function renderResults() {
  document.querySelector("#results").innerHTML = ({
    rooms:renderRooms, audit:renderAudit, main:({ agenda:renderAgenda, week:renderWeek, desk:renderDesk })[variant],
  })[state.view]();
  updateBatchBar();
}
function counters(stats) {
  return `<div class="stats">${stats.map(([label,count,symbol,kind]) => `<div class="stat"><div class="symbol ${kind}">${icon(symbol)}</div><div><strong>${count}</strong><span>${label}</span></div></div>`).join("")}</div>`;
}
function dayStats(rows) {
  return counters([["Actividades",rows.length,"calendar-event",""],["Publicadas",rows.filter(row=>row.published&&!row.paused).length,"check2-circle","green"],["Sin sala",rows.filter(row=>!row.rooms.length&&!row.paused).length,"door-open","violet"],["Suspendidas",rows.filter(row=>row.paused).length,"pause-circle","amber"]]);
}
function rowActions(row) {
  const id = `data-id="${row.id}"`;
  return `<div class="activity-actions">${iconBtn("Ver detalle","eye","detail",id)}${iconBtn("Editar actividad","pencil","edit",id+(row.allowed.edit?"":" disabled"))}${iconBtn("Asignar salas","door-open","assign",id+(row.allowed.rooms?"":" disabled"))}</div>`;
}
const roomBusy = (room,date,start,end) => records.filter(row => row.date === date && !row.paused && row.rooms.includes(room) && overlaps({start,end},row)).sort(byTime);
function renderAgenda() {
  const rows = dayRecords(state.date,true);
  const availability = rooms.slice(0,4).map(room => [room,roomBusy(room.name,state.date,state.hour,state.until).length]);
  return `${dayStats(rows)}<div class="split">${agendaList(rows,"Actividades del día")}
    <aside class="right-stack"><section class="panel">${panelHead("Disponibilidad")}<div class="panel-body">
    <small>${state.hour}–${state.until} · ${esc(rooms[0]?.sector || "")}</small>
    ${availability.map(([room,busy])=>`<div class="room-line"><b>${esc(room.name)}</b>${busy?badge("Ocupada","amber"):badge("Disponible","green")}</div>`).join("")}
    <button class="link-btn" data-action="view" data-view="rooms">Ver todas las salas</button></div></section>
    <section class="panel">${panelHead("Acciones rápidas")}<div class="panel-body">
      <button class="shortcut" data-action="move"><span class="symbol">${icon("calendar2-range")}</span><span>Reprogramar día<small>Revisar y mover varias actividades</small></span></button>
      <button class="shortcut" data-action="view" data-view="audit"><span class="symbol">${icon("clock-history")}</span><span>Ver auditoría<small>Consultar movimientos recientes</small></span></button>
    </div></section></aside></div>`;
}
function agendaList(rows,title,extra="") {
  const blocks = [...new Set(rows.map(row=>row.start))];
  const page = paginate(state.block?rows.filter(row=>row.start===state.block):rows,16);
  return `<section class="panel">${panelHead(title,`<div class="actions">${extra}${badge(rows.length+" en la jornada")}</div>`)}
    ${rows.length>16 ? `<div class="agenda-controls">${combo("agenda-block","Inicio del bloque",["",...blocks],state.block,"Todos los horarios")}${pager(page)}</div>` : ""}
    ${page.rows.length ? `<div class="timeline">${page.rows.map(row => `<article class="timeline-row">
      <div class="time-label"><b>${row.start}</b><small>${row.end}</small></div>
      <div class="activity-card ${row.category === "No docente"?"other":""} ${row.paused?"paused":""}"><div class="activity-line"><div><div class="activity-title"><b>${esc(row.title)}</b>${statusBadge(row)}</div>
      <p class="meta">${esc([row.type,row.person,roomNames(row)].filter(Boolean).join(" · "))}</p></div>${rowActions(row)}</div></div></article>`).join("")}</div>` : empty("No hay actividades con estos filtros.")}</section>`;
}
function renderWeek() {
  if (state.weekFocus) return agendaList(dayRecords(state.date,true),fullDate(state.date),btn("Volver a la semana","arrow-left","week-back"));
  const previewLimit = 5;
  const first = weekStart(state.date);
  const days = Array.from({length:7},(_,index)=>addDays(first,index));
  const lists = days.map(date=>dayRecords(date,true));
  return `<section class="panel">${panelHead("Programación de la semana",`<div class="actions">${categoryBadge({category:"Docente"})}${categoryBadge({category:"No docente"})}${badge("Suspendida","amber")}</div>`)}
  <div class="week-wrap"><div class="week-grid">${days.map((date,index)=>`<section class="week-day ${date===state.date?"active":""}"><div class="week-day-head">
    <button type="button" data-action="choose-day" data-date="${date}" aria-pressed="${date===state.date}">${dateFormat(date,{weekday:"short",day:"numeric"})}</button>
    <small>${lists[index].length} act.</small></div>
    ${lists[index].slice(0,previewLimit).map(row=>`<button class="week-item ${row.category==="No docente"?"other":""} ${row.paused?"paused":""}" data-action="detail" data-id="${row.id}">
      <span>${row.start}–${row.end}</span><b>${esc(row.title)}</b><span>${esc(roomNames(row))}${row.paused?" · suspendida":""}</span></button>`).join("") || '<p class="week-empty">Sin actividades</p>'}
    ${lists[index].length>previewLimit?`<button class="link-btn week-more" data-action="week-open" data-date="${date}">Ver las ${lists[index].length} actividades</button>`:""}</section>`).join("")}</div></div></section>`;
}
function deskRows() {
  const keys = { start:row=>row.start, title:row=>row.title, room:roomNames, status:row=>row.paused?"Suspendida":row.published?"Publicada":"Sin publicar" };
  const get = keys[state.sort];
  return dayRecords(state.date,true).filter(statusMatches).sort((a,b)=>(state.reversed?-1:1)*get(a).localeCompare(get(b),"es") || byTime(a,b));
}
function renderDesk() {
  const day = dayRecords(state.date,true);
  const page = paginate(deskRows(),25);
  const tabs = [["","Todas"],["missing","Sin sala"],["unpublished","Sin publicar"],["paused","Suspendidas"]];
  const sortable = (key,label) => `<th scope="col" ${state.sort===key?`aria-sort="${state.reversed?"descending":"ascending"}"`:""}><button data-action="sort" data-key="${key}">${label}${state.sort===key?state.reversed?" ↑":" ↓":""}</button></th>`;
  return `${dayStats(day)}<section class="panel">${panelHead("Actividades de la jornada",`<div class="tabs" aria-label="Estado">${tabs.map(([key,label])=>`<button class="tab" data-action="status" data-key="${key}" aria-pressed="${key===state.status}">${label}</button>`).join("")}</div>`)}
    <div class="batch-bar" id="selection-bar" hidden></div>${page.pages>1?`<div class="results-tools">${btn("Seleccionar todos los resultados","check2-square","select-filtered")}${pager(page)}</div>`:""}
    ${page.rows.length ? `<div class="table-wrap"><table><thead><tr><th class="select-cell"><input type="checkbox" id="select-all" aria-label="Seleccionar actividades de esta página" title="Seleccionar actividades de esta página"></th>${sortable("start","Horario")}${sortable("title","Actividad")}${sortable("room","Ubicación")}${sortable("status","Estado")}<th scope="col">Acciones</th></tr></thead>
    <tbody>${page.rows.map(row=>`<tr class="${state.selected.has(row.id)?"marked":""}"><td><input type="checkbox" data-select-row="${row.id}" aria-label="Seleccionar ${esc(row.title)}" ${state.selected.has(row.id)?"checked":""} ${row.allowed.edit?"":"disabled"}></td>
    <td class="nowrap"><b>${row.start}</b><small>hasta ${row.end}</small></td><td class="row-title"><b>${esc(row.title)}</b><small>${esc(row.type)} · ${esc(row.course || row.person)}</small></td>
    <td>${esc(roomNames(row))}</td><td>${statusBadge(row)}</td><td>${rowActions(row)}</td></tr>`).join("")}</tbody></table></div>` : empty("No hay actividades con estos filtros.")}</section>`;
}
function updateBatchBar() {
  const bar = document.querySelector("#selection-bar");
  if (!bar) return;
  const count = state.selected.size;
  const check = document.querySelector("#select-all");
  if (check) {
    const page = [...document.querySelectorAll("[data-select-row]:not(:disabled)")];
    const selected = page.filter(input=>input.checked).length;
    check.checked = selected > 0 && selected === page.length;
    check.indeterminate = selected > 0 && selected < page.length;
    check.disabled = page.length === 0;
  }
  bar.hidden = count === 0;
  bar.innerHTML = count ? `<strong>${count} ${count===1?"actividad seleccionada":"actividades seleccionadas"}</strong><div class="actions">${btn("Limpiar selección","x-circle","deselect")}${btn("Reprogramar selección","calendar2-range","move-selected","create")}</div>` : "";
}
function renderRooms() {
  if (!state.hour || !state.until || state.hour >= state.until) return `<p class="feedback error">La hora de término debe ser posterior a la de inicio.</p>`;
  const list = matchingRooms(state.sector).filter(room=>includes(room.name+" "+room.feature,state.query));
  const page = paginate(list,12);
  return list.length ? `<section class="room-grid" aria-label="Disponibilidad de salas">${page.rows.map(room=>{
    const busy = roomBusy(room.name,state.date,state.hour,state.until);
    return `<article class="panel room-card"><div class="activity-title"><span class="room-symbol">${icon("building")}</span>${busy.length?badge("Ocupada","amber"):badge("Disponible","green")}</div>
    <div><h2>${esc(room.name)}</h2><p class="room-caption">${esc(room.sector)} · ${esc(room.feature)}</p></div>
    <div>${busy.map(row=>`<div class="schedule-slot"><b>${row.start}–${row.end}</b><br><button class="link-btn" data-action="detail" data-id="${row.id}">${esc(row.title)}</button></div>`).join("") || btn("Crear actividad aquí","plus-lg","new","clear",`data-room="${esc(room.name)}"`)}</div></article>`;
  }).join("")}</section>${pager(page)}` : empty("No hay salas con estos filtros.");
}
function renderAudit() {
  const list = journal.map((entry,index)=>({entry,index})).filter(({entry})=>
    includes(entry.id+" "+entry.record.title+" "+entry.detail,state.auditQuery) && (!state.auditAction || entry.action===state.auditAction));
  const page = paginate(list,25);
  return `<section class="panel">${panelHead("Historial de movimientos",badge(list.length+" registros"))}${list.length?`<div class="table-wrap"><table><thead><tr><th>Fecha y hora</th><th>Actividad</th><th>Movimiento</th><th>Responsable</th><th>Detalle</th></tr></thead><tbody>
  ${page.rows.map(({entry,index})=>`<tr><td class="nowrap">${esc(entry.time)}</td><td class="row-title"><b>${esc(entry.record.title)}</b><small>Folio ${entry.id}</small></td><td>${badge(entry.action)}</td><td>Administración</td><td>${iconBtn("Ver cambio","eye","audit-detail",`data-id="${index}"`)}</td></tr>`).join("")}</tbody></table></div>${pager(page)}`:empty("No hay movimientos con estos filtros.")}</section>`;
}

