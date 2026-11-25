function showDialog(title, subtitle, body, footer="", style="") {
  closeCombo();
  if (!dialog.open) dialogTrigger = document.activeElement;
  dialog.className = style;
  dialog.innerHTML = `<header class="modal-head"><div><h2 id="dialog-title" tabindex="-1">${esc(title)}</h2><p>${esc(subtitle)}</p></div>${iconBtn("Cerrar","x-lg","close")}</header>
  <div class="modal-body">${body}</div><footer class="modal-foot actions">${footer}</footer>`;
  if (!dialog.open) dialog.showModal();
  dialog.querySelector("#dialog-title").focus();
}
function closeDialog() {
  closeCombo();
  modalState = null;
  dialog.close();
  dialog.replaceChildren();
}
dialog.addEventListener("cancel", event => { event.preventDefault(); closeDialog(); });
dialog.addEventListener("close", () => {
  if (!dialog.open && dialogTrigger?.isConnected) dialogTrigger.focus();
});
const descriptionField = value => `<div class="form-floating span-all"><textarea class="form-control" id="f-description" maxlength="1000" placeholder="Descripción">${esc(value)}</textarea><label for="f-description">Descripción</label></div>`;
const details = entries => `<dl class="details">${entries.map(([label,value])=>`<div><dt>${esc(label)}</dt><dd>${esc(value || "—")}</dd></div>`).join("")}</dl>`;
const save = (label="Guardar",action="review-form") => btn(label,"save",action,"save");
function openDetail(id) {
  const row = current(id);
  if (!row) return;
  modalState = { kind:"detail", id:row.id };
  const attr = `data-id="${row.id}"`;
  const permitted = (key) => attr + (row.allowed[key]?"":" disabled");
  showDialog(row.title,"Folio " + row.id,`<div class="actions">${categoryBadge(row)}${statusBadge(row)}${row.paused && row.published ? badge("Publicada antes de la suspensión","green") : ""}</div>
    <p>${esc(row.description || "Sin descripción.")}</p>
    ${details([["Fecha",fullDate(row.date)],["Horario",row.start+"–"+row.end],["Tipo",row.type],["Responsable",row.person],["Curso / sección",row.course ? row.course+" · "+row.section : ""],["Escuela",row.school],["Período",row.period],["Módulo",row.module],["Salas",roomNames(row)],["Préstamo a",row.loan]])}
    <div class="actions">${btn(row.paused?"Reactivar":"Suspender",row.paused?"play-circle":"pause-circle","pause","clear",permitted("pause"))}${btn("Eliminar","trash","remove","danger",permitted("remove"))}</div>`,
    btn("Cerrar","x-circle","close")+btn("Asignar salas","door-open","assign","clear",permitted("rooms"))+btn("Editar","pencil","edit","create",permitted("edit")),"drawer");
}
function openAudit(index) {
  const entry = journal[index];
  if (!entry) return;
  const slot = row => fullDate(row.date)+" · "+row.start+"–"+row.end+" · "+roomNames(row);
  const fields = { title:"Título", description:"Descripción", category:"Categoría", type:"Tipo", person:"Responsable",
    course:"Curso", section:"Sección", school:"Escuela", period:"Período", module:"Bloque horario", loan:"Préstamo" };
  const changes = entry.before ? Object.entries(fields)
    .filter(([key])=>entry.before[key]!==entry.record[key])
    .map(([key,label])=>[label,(entry.before[key]||"—")+" → "+(entry.record[key]||"—")]) : [];
  if (entry.before && entry.before.published!==entry.record.published) changes.push(["Publicación",entry.record.published?"Sin publicar → Publicada":"Publicada → Sin publicar"]);
  showDialog(entry.record.title,"Folio " + entry.id,`<div class="actions">${badge(entry.action)}<small>${esc(entry.time)} · Administración</small></div><p>${esc(entry.detail)}</p>
    ${details(entry.before?[["Antes",slot(entry.before)],["Después",entry.action==="Eliminación"?"Eliminada":slot(entry.record)],...changes]:[["Registro",slot(entry.record)]])}`,btn("Cerrar","x-circle","close"),"drawer");
}
function defaultActivity(room) {
  return { id:0, title:"", description:"", category:"Docente", type:"Cátedra", date:state.date, start:room?state.hour:"08:30",
    end:room?state.until:"10:00", person:"", course:"", section:"", school:schools[0], period:periods[0],
    module:"", loan:"", rooms:room?[room]:[], published:false, paused:false, allowed:{edit:true,rooms:true,pause:true,remove:true} };
}
function openForm(id, room) {
  const existing = current(id);
  if (existing && !existing.allowed.edit) return;
  modalState = { kind:"form", original:existing, draft:existing?{...existing,rooms:[...existing.rooms]}:defaultActivity(room), recurring:false, repeatUntil:"", loaned:!!existing?.loan, error:"" };
  renderActivityForm();
}
function renderActivityForm() {
  const { original,draft,recurring,repeatUntil,loaned,error } = modalState;
  const teaching = draft.category==="Docente";
  showDialog(original?"Editar actividad":"Nueva actividad","Completa los datos y revisa el cambio antes de guardar.",`
    ${error?`<p class="feedback error" role="alert">${esc(error)}</p>`:""}
    <form id="activity-form"><div class="form-grid three">
      ${combo("f-category","Categoría",Object.keys(types),draft.category)}
      ${combo("f-type","Tipo",types[draft.category],draft.type)}
      ${combo("f-person",teaching?"Docente responsable":"Responsable",people,draft.person,"Buscar persona")}
      <div class="span-all">${field("f-title","Título","text",draft.title,'maxlength="200" required')}</div>
      ${teaching?`${combo("f-school","Escuela",schools,draft.school)}${combo("f-period","Período",periods,draft.period)}${field("f-section","Sección","text",draft.section,'maxlength="12"')}`:""}
      ${teaching?`<div class="span-all">${combo("f-course","Curso",courses,draft.course,"Buscar por código o nombre")}</div>`:""}
      ${descriptionField(draft.description)}
      ${field("f-date","Fecha","date",draft.date,'required')}${field("f-start","Inicio","time",draft.start,'required')}${field("f-end","Término","time",draft.end,'required')}
      ${combo("f-module","Bloque horario",["",...modules],draft.module,"Horario personalizado")}
      <div class="span-all"><div class="feedback"><strong>Salas</strong> · ${esc(roomNames(draft))} &nbsp; ${draft.allowed.rooms?btn("Buscar salas","door-open","form-rooms"):""}</div></div>
      <div class="checks span-all">${checkbox("f-published","Publicar actividad",draft.published)}${!original?checkbox("f-recurring","Repetir cada semana",recurring):""}${checkbox("f-loaned","Préstamo de sala",loaned)}</div>
      ${recurring?field("f-repeat","Repetir hasta","date",repeatUntil):""}
      ${loaned?combo("f-loan","Préstamo a",people,draft.loan,"Buscar persona o equipo"):""}
    </div></form>`,formBack()+save("Revisar y guardar"),"wide");
}
function readForm() {
  const {draft}=modalState;
  for (const key of ["title","description","section","date","start","end"]) {
    const control = document.querySelector("#f-"+key);
    if (control) draft[key] = control.value.trim();
  }
  draft.published = document.querySelector("#f-published").checked;
  const repeat = document.querySelector("#f-repeat");
  if (repeat) modalState.repeatUntil = repeat.value;
}
function activityCandidates() {
  const { draft, recurring, repeatUntil, loaned } = modalState;
  if (!draft.title || !draft.category || !draft.type || !draft.person) return "Completa título, categoría, tipo y responsable.";
  if (draft.category==="Docente" && (!draft.school || !draft.period || !draft.course || !draft.section)) return "Completa escuela, período, curso y sección.";
  if (!draft.date || draft.date < demoDay || !draft.start || !draft.end || draft.start >= draft.end) return "Elige una fecha desde el 23 de noviembre y un horario válido.";
  if (loaned && (!draft.loan || !draft.rooms.length)) return "Selecciona a quién se presta la sala y asigna al menos una sala.";
  if (recurring && (!repeatUntil || repeatUntil < addDays(draft.date,7) || repeatUntil > addDays(draft.date,364))) return "Elige una fecha final entre una y 52 semanas después de la primera actividad.";
  const candidates = [{...draft}];
  for (let next=addDays(draft.date,7); recurring && next<=repeatUntil; next=addDays(next,7)) candidates.push({...draft,date:next});
  const blocked = candidates.find(candidate=>conflict(candidate,records));
  if (blocked) return `Hay un choque de sala el ${fullDate(blocked.date)} con ${conflict(blocked,records).title}.`;
  return candidates;
}
function reviewForm() {
  readForm();
  const candidates = activityCandidates();
  if (typeof candidates === "string") {
    modalState.error = candidates;
    renderActivityForm();
    return;
  }
  modalState.error = "";
  const row = candidates[0];
  showDialog("Confirmar guardado",modalState.original?"Revisa los datos que se actualizarán.":"Revisa las actividades que se crearán.",`
    <p><strong>${esc(row.title)}</strong> · ${esc(row.category)}</p>
    ${details([["Horario",row.start+"–"+row.end],["Salas",roomNames(row)],["Publicación",row.published?"Publicada":"Sin publicar"],["Actividades",String(candidates.length)]])}
    <p class="feedback">${candidates.map(candidate=>fullDate(candidate.date)).join(" · ")}</p>`,
    btn("Volver a edición","arrow-left","back-form")+save("Guardar","commit-form"));
}
function clearMainFilters() {
  Object.assign(state,{category:"",sector:"",room:"",query:"",status:"",block:"",page:1});
  state.selected.clear();
}
function navigate(view,preserveQuery=false) {
  state.view = view;
  state.weekFocus = false;
  if (!preserveQuery) clearMainFilters();
  renderShell();
}
function commitForm() {
  const candidates = activityCandidates();
  if (typeof candidates === "string") {
    modalState.error = candidates;
    renderActivityForm();
    return;
  }
  const original = modalState.original;
  if (original && current(original.id) !== original) return notice("La actividad cambió. Vuelve a abrirla.",true);
  for (const draft of candidates) {
    const row = {...draft,id:original?draft.id:nextId++};
    records = original ? records.map(item=>item.id===row.id?row:item) : [...records,row];
    log(original?"Edición":"Creación",row,`${fullDate(row.date)} · ${row.start}–${row.end} · ${roomNames(row)}.`,original);
  }
  state.date = candidates[0].date;
  const count = candidates.length;
  closeDialog();
  navigate("main");
  notice(original?"Actividad actualizada.":count===1?"Actividad creada.":`${count} actividades creadas.`);
}
function openRoomPicker(id, fromForm=false) {
  if (fromForm) {
    readForm();
    const {draft}=modalState;
    if (!draft.date || !draft.start || !draft.end || draft.start >= draft.end) {
      modalState.error = "Indica fecha y un horario válido antes de buscar salas.";
      renderActivityForm();
      return;
    }
    modalState = { kind:"picker", form:modalState, row:draft, chosen:new Set(draft.rooms), sector:"", query:"" };
  } else {
    const row = current(id);
    if (!row?.allowed.rooms) return;
    modalState = { kind:"picker", row, chosen:new Set(row.rooms), sector:"", query:"" };
  }
  renderRoomPicker();
}
function roomPickerList() {
  const {row,chosen,sector,query}=modalState;
  const matches = matchingRooms(sector).filter(room=>includes(room.name+" "+room.feature,query));
  return matches.length ? matches.map((room,index)=>{
    const blocked = conflict({...row,rooms:[room.name],paused:false},records);
    return `<div class="room-line"><div>${checkbox("r-choice-"+index,room.name,chosen.has(room.name),`data-room-choice="${esc(room.name)}" ${blocked&&!chosen.has(room.name)?"disabled":""}`)}<small>${esc(room.feature)}${blocked?" · "+esc(blocked.title):""}</small></div>${blocked?badge("Ocupada","amber"):badge("Disponible","green")}</div>`;
  }).join("") : empty("No hay salas con estos filtros.");
}
function renderRoomPicker() {
  const {row,chosen,sector,query,form}=modalState;
  showDialog("Asignar salas",`${fullDate(row.date)} · ${row.start}–${row.end}`,`
    <div class="form-grid">${combo("r-sector","Sector",["",...sectors()],sector,"Todos")}${field("r-query","Buscar sala","search",query)}</div>
    <p class="feedback" id="r-summary">${esc([...chosen].join(", ") || "Ninguna sala seleccionada.")}</p><div id="r-list">${roomPickerList()}</div>`,
    (form?btn("Volver a edición","arrow-left","back-picker"):formBack())+save(form?"Usar selección":"Revisar asignación","review-rooms"));
}
function reviewRooms() {
  const {row,chosen,form}=modalState;
  const newRow = {...row,rooms:[...chosen]};
  const clash = conflict({...newRow,paused:false},records);
  if (clash) return notice("La selección tiene un choque con "+clash.title+".",true);
  if (form) {
    form.draft.rooms = newRow.rooms;
    form.error = "";
    modalState = form;
    renderActivityForm();
    return;
  }
  if (row.loan && !chosen.size) return notice("El préstamo requiere al menos una sala.",true);
  showDialog("Confirmar asignación de salas",row.title,details([["Asignación actual",roomNames(row)],["Nueva asignación",roomNames(newRow)],["Fecha",fullDate(row.date)],["Horario",row.start+"–"+row.end]]),
    btn("Volver a salas","arrow-left","back-rooms")+save("Guardar","commit-rooms"));
}
function commitRooms() {
  const {row,chosen}=modalState;
  const changed = {...row,rooms:[...chosen]};
  if (current(row.id)!==row || !row.allowed.rooms || conflict({...changed,paused:false},records)) return notice("La asignación cambió. Revisa la disponibilidad.",true);
  records = records.map(item=>item.id===row.id?changed:item);
  log("Salas",changed,`${roomNames(row)} → ${roomNames(changed)}.`,row);
  closeDialog();
  state.selected.clear();
  renderResults();
  notice("Asignación de salas actualizada.");
}
function openStatus(id, removing=false) {
  const row = current(id);
  if (!row?.allowed[removing?"remove":"pause"]) return;
  const action = removing?"Eliminar":row.paused?"Reactivar":"Suspender";
  modalState = { kind:"status", row, removing, action };
  showDialog(action+" actividad",row.title,`<p>${removing?"Esta actividad saldrá de la programación. Su movimiento quedará en auditoría.":row.paused?"La actividad volverá a la programación y ocupará sus salas si siguen disponibles.":"La actividad quedará suspendida y liberará sus salas."}</p>
    ${details([["Fecha",fullDate(row.date)],["Horario",row.start+"–"+row.end],["Salas",roomNames(row)],["Folio",String(row.id)]])}`,
    formBack()+btn("Confirmar "+action.toLowerCase(),removing?"trash":row.paused?"play-circle":"pause-circle","commit-status",removing?"danger":"save"));
}
function commitStatus() {
  const {row,removing,action}=modalState;
  const changed = {...row,paused:!row.paused};
  if (current(row.id)!==row) return notice("La actividad cambió. Vuelve a abrirla.",true);
  const clash = !removing && conflict(changed,records);
  if (clash) return notice("No se puede reactivar. La sala está ocupada por "+clash.title+".",true);
  records = removing ? records.filter(item=>item.id!==row.id) : records.map(item=>item.id===row.id?changed:item);
  log(removing?"Eliminación":row.paused?"Reactivación":"Suspensión",removing?row:changed,action+" actividad.",row);
  closeDialog();
  state.selected.clear();
  renderResults();
  notice(removing?"Actividad eliminada.":row.paused?"Actividad reactivada.":"Actividad suspendida.");
}

function openMove(selected) {
  const ids = selected ? [...state.selected] : dayRecords(state.date).filter(row=>row.allowed.edit).map(row=>row.id);
  modalState = { kind:"move", selected, origin:state.date, target:addDays(state.date,1), ids, excluded:new Set(), replacements:new Map(), page:1, confirmPage:1 };
  renderMove();
}
function indexRoomBookings(rows) {
  const index = new Map();
  for (const row of rows) {
    if (row.paused) continue;
    for (const name of row.rooms) {
      if (!index.has(name)) index.set(name,[]);
      index.get(name).push(row);
    }
  }
  return index;
}
function indexedConflict(candidate,index) {
  if (candidate.paused) return null;
  for (const room of candidate.rooms) {
    const clash = index.get(room)?.find(row=>row.id!==candidate.id && overlaps(candidate,row));
    if (clash) return clash;
  }
  return null;
}
function movePlan() {
  const {origin,target,ids,excluded,replacements}=modalState;
  if (!target || target<demoDay || target===origin) return { items:[], valid:false, index:new Map() };
  const recordsById = new Map(records.map(row=>[row.id,row]));
  const items = ids.flatMap(id=>{
    const row = recordsById.get(id);
    if (!row?.allowed.edit || row.date!==origin) return [];
    const candidate = {...row,date:target,rooms:row.rooms.map((name,position)=>replacements.get(id+"-"+position) || name)};
    return [{row,candidate,included:!excluded.has(id)}];
  });
  const selected = items.filter(item=>item.included);
  const index = indexRoomBookings([...records.filter(row=>row.date===target),...selected.map(item=>item.candidate)]);
  for (const item of items) {
    item.clash = item.included && indexedConflict(item.candidate,index);
  }
  return {items,index,valid:selected.length>0 && !selected.some(item=>item.clash)};
}
function movePreview({items,index,valid}) {
  const included=items.filter(item=>item.included);
  const clashCount=included.filter(item=>item.clash).length;
  const target=modalState.target;
  const validDate=target && target>=demoDay && target!==modalState.origin;
  const page=paginate([...items].sort((a,b)=>Number(!!b.clash)-Number(!!a.clash)),20,modalState.page);
  const message=!validDate?"Selecciona una fecha distinta desde el 23 de noviembre.":!items.length?"No hay actividades que se puedan reprogramar en el día de origen.":clashCount?`${clashCount} ${clashCount===1?"actividad con choque":"actividades con choque"}. Elige otra sala o desmarca esas actividades.`:`${included.length} de ${items.length} actividades para mover.${included.some(item=>!item.candidate.rooms.length)?" Las actividades sin sala conservarán ese estado.":""}`;
  return `<p class="feedback ${clashCount||!validDate?"error":valid?"ok":""}" role="status">${esc(message)}</p>
  ${items.length?`<div class="table-wrap"><table class="move-table"><thead><tr><th>Actividad</th><th>Horario</th><th>Sala original</th><th>Destino</th></tr></thead><tbody>
    ${page.rows.map(({row,candidate,included,clash})=>{
      const roomControls = included && row.allowed.rooms ? row.rooms.map((original,position)=>{
        const replacement = modalState.replacements.get(row.id+"-"+position);
        const blocked = indexedConflict({...candidate,rooms:[candidate.rooms[position]]},index);
        if (!blocked && !replacement) return "";
        const alternatives = rooms.map(room=>room.name).filter(name=>
          !candidate.rooms.some((room,other)=>other!==position && room===name) &&
          !indexedConflict({...candidate,rooms:[name]},index));
        const controlId = "move-room-"+row.id+(row.rooms.length>1?"-"+position:"");
        return `<div class="replacement">${row.rooms.length>1?`<small>${esc(original)}${blocked?" · coincide con "+esc(blocked.title):""}</small>`:""}
          ${alternatives.length ? combo(controlId,"Sala alternativa para "+row.title+" ("+original+")",["",...alternatives],replacement||"","Elegir otra sala",true) : '<small>Sin salas alternativas disponibles.</small>'}</div>`;
      }).join("") : "";
      return `<tr>
      <td><label class="choice"><input type="checkbox" aria-label="Incluir ${esc(row.title)}" data-include-move="${row.id}" ${included?"checked":""}><b>${esc(row.title)}</b></label><small>${esc(row.category)}${row.paused?" · suspendida":""}</small></td>
      <td class="nowrap">${row.start}–${row.end}</td><td>${esc(roomNames(row))}</td><td>
      ${included?clash?`${badge("Choque","red")}<small>Coincide con ${esc(clash.title)}.</small>`:`${badge(roomNames(candidate),candidate.rooms.length?"green":"")}`:`${badge("Se queda en origen")}`}
      ${roomControls}</td>
    </tr>`;
    }).join("")}</tbody></table></div>${pager(page,"move-page")}`:""}`;
}
function updateMovePreview(focusId="") {
  const plan = movePlan();
  document.querySelector("#move-preview").innerHTML = movePreview(plan);
  dialog.querySelector('[data-action="review-move"]').disabled = !plan.valid;
  if (focusId) {
    const moved = dialog.querySelector(`[data-include-move="${focusId}"]`);
    if (moved) moved.focus({preventScroll:true});
  }
}
function renderMove() {
  const {selected,origin,target}=modalState;
  const plan=movePlan();
  showDialog(selected?"Reprogramar selección":"Reprogramar día",selected?"Revisa las actividades seleccionadas antes de moverlas.":"Revisa las actividades del día, incluso si hay filtros activos en el calendario.",`
    <div class="form-grid">${field("move-origin","Fecha de origen","date",origin,selected?"readonly":`min="${demoDay}"`)}${field("move-target","Fecha de destino","date",target,`min="${demoDay}"`)}</div>
    <p class="muted">Se conservan los horarios, el estado de publicación y las salas que estén disponibles.</p>
    <div id="move-preview">${movePreview(plan)}</div>`,
    formBack()+btn("Revisar traslado","calendar2-check","review-move","create",plan.valid?"":"disabled"),"wide");
}
function reviewMove() {
  const {items,valid}=movePlan();
  if (!valid) return;
  const moving=items.filter(item=>item.included);
  const page=paginate(moving,20,modalState.confirmPage);
  const {origin,target}=modalState;
  showDialog("Confirmar reprogramación",`${moving.length} ${moving.length===1?"actividad se moverá":"actividades se moverán"} en una sola operación.`,`
    ${details([["Origen",fullDate(origin)],["Destino",fullDate(target)]])}
    <div class="table-wrap"><table><thead><tr><th>Actividad</th><th>Horario</th><th>Salas en destino</th></tr></thead><tbody>${page.rows.map(({row,candidate})=>`<tr><td>${esc(row.title)}</td><td>${row.start}–${row.end}</td><td>${esc(roomNames(candidate))}</td></tr>`).join("")}</tbody></table></div>${pager(page,"confirm-page")}
    <p class="feedback">Cada cambio quedará registrado en Auditoría.</p>`,btn("Volver a revisión","arrow-left","back-move")+save("Confirmar traslado","commit-move"),"wide");
}
function commitMove() {
  const {items,valid}=movePlan();
  if (!valid) return renderMove();
  const moving=items.filter(item=>item.included);
  const updates=new Map(moving.map(item=>[item.row.id,item.candidate]));
  records=records.map(row=>updates.get(row.id) || row);
  for (const {row,candidate} of moving) {
    log("Reprogramación",candidate,`${shortDate(row.date)} → ${shortDate(candidate.date)}. ${roomNames(row)} → ${roomNames(candidate)}.`,row);
  }
  state.date=modalState.target;
  closeDialog();
  navigate("main");
  notice(moving.length===1?"Actividad reprogramada.":`${moving.length} actividades reprogramadas.`);
}
function closeCombo() {
  if (!comboState) return;
  const {input,popup}=comboState;
  input.value=input.dataset.value;
  input.setAttribute("aria-expanded","false");
  input.removeAttribute("aria-activedescendant");
  input.removeAttribute("aria-controls");
  popup.remove();
  comboState=null;
}
function renderCombo(query="") {
  const {input,popup}=comboState;
  const options=JSON.parse(input.dataset.options).filter(option=>!query||includes(option,query));
  comboState.options=options;
  comboState.index=options.length?0:-1;
  const rect=input.getBoundingClientRect();
  const spaceBelow=window.innerHeight-rect.bottom;
  popup.style.left=rect.left+"px";
  popup.style.width=rect.width+"px";
  popup.style.maxHeight=Math.max(70,Math.min(220,Math.max(spaceBelow,rect.top)-8))+"px";
  if (spaceBelow<150 && rect.top>spaceBelow) {
    popup.style.bottom=(window.innerHeight-rect.top+3)+"px";
    popup.style.top="auto";
  } else {
    popup.style.top=(rect.bottom+3)+"px";
    popup.style.bottom="auto";
  }
  const emptyOption = input.id.startsWith("move-room-") ? "Conservar sala original" : input.placeholder;
  popup.innerHTML=options.length?options.map((option,index)=>`<li role="presentation"><button type="button" id="${input.id}-o${index}" role="option" tabindex="-1" data-action="option" data-index="${index}" aria-selected="${index===0}">${esc(option || emptyOption)}</button></li>`).join(""):'<li role="presentation"><p>Sin coincidencias</p></li>';
  if (options.length) input.setAttribute("aria-activedescendant",input.id+"-o0");
  else input.removeAttribute("aria-activedescendant");
}
function openCombo(input,query="") {
  if (comboState?.input===input) return renderCombo(query);
  closeCombo();
  const popup=document.createElement("ul");
  popup.className="combo-popup";
  popup.id=input.id+"-options";
  popup.setAttribute("role","listbox");
  popup.setAttribute("aria-label",input.labels[0].textContent);
  (dialog.contains(input)?dialog:document.body).append(popup);
  comboState={input,popup};
  input.setAttribute("aria-expanded","true");
  input.setAttribute("aria-controls",popup.id);
  renderCombo(query);
}
function chooseOption(index) {
  if (!comboState || comboState.options[index]===undefined) return;
  const {input,options}=comboState;
  const value=options[index];
  input.dataset.value=value;
  closeCombo();
  input.focus();
  handleChoice(input.id,value);
}
function handleChoice(id,value) {
  if (id==="agenda-block") {
    Object.assign(state,{ block:value,page:1 });
    renderResults();
    document.querySelector("#agenda-block")?.focus();
    return;
  }
  const filter = { "filter-category":"category", "filter-sector":"sector", "filter-room":"room", "audit-action":"auditAction" }[id];
  if (filter) {
    state[filter]=value;
    Object.assign(state,{ block:"",page:1 });
    state.selected.clear();
    if (filter==="sector") {
      state.room="";
      renderWorkspace();
      document.querySelector("#filter-sector").focus();
    } else {
      renderResults();
    }
    return;
  }
  if (id==="r-sector") {
    modalState.sector=value;
    document.querySelector("#r-list").innerHTML=roomPickerList();
    return;
  }
  if (id.startsWith("move-room-")) {
    const [rowId,position="0"]=id.slice(10).split("-");
    const key=rowId+"-"+position;
    if (value) modalState.replacements.set(key,value);
    else modalState.replacements.delete(key);
    updateMovePreview(rowId);
    return;
  }
  if (modalState?.kind==="form" && id.startsWith("f-")) {
    readForm();
    const key=id.slice(2);
    const {draft}=modalState;
    draft[key]=value;
    modalState.error="";
    if (key==="category") {
      draft.type=types[value][0];
      draft.course="";
      draft.section="";
      draft.school=value==="Docente"?schools[0]:"";
      draft.period=value==="Docente"?periods[0]:"";
      renderActivityForm();
      document.querySelector("#f-category").focus();
    }
    if (key==="module" && value) {
      const [, start, end]=value.match(/(\d\d:\d\d)–(\d\d:\d\d)/);
      draft.start=start;
      draft.end=end;
      document.querySelector("#f-start").value=start;
      document.querySelector("#f-end").value=end;
    }
  }
}
function changeDate(date,focusSelector) {
  if (!date) return;
  state.date=date;
  Object.assign(state,{ page:1,block:"" });
  state.selected.clear();
  renderWorkspace();
  document.querySelector(focusSelector)?.focus({preventScroll:true});
}
function focusPager(action,button) {
  const label = button.getAttribute("aria-label");
  const matching = document.querySelector(`[data-action="${action}"][aria-label="${label}"]:not(:disabled)`);
  (matching || document.querySelector(`[data-action="${action}"]:not(:disabled)`))?.focus({preventScroll:true});
}
function openScenario() {
  modalState = { kind:"scenario" };
  const count = globalThis.activityLoadSample.rows.length;
  showDialog("Datos de prueba","Elige los datos de esta propuesta. Al cambiar de escenario se reinician sus cambios de prueba.",`
    <div class="scenario-options">
      <article><div><h3>Ejemplo guiado</h3><p>Incluye el choque de sala de Cálculo I.</p></div>${btn("Cargar ejemplo","calendar3","scenario-demo")}</article>
      <article><div><h3>Jornada de carga</h3><p>${count} actividades con horarios y ocupación de salas derivados de results.json.</p></div>${btn("Cargar jornada","calendar3","scenario-sample","create")}</article>
    </div>
    <div class="import-box"><label for="sample-file"><strong>Importar otro resultado JSON</strong></label><p>Usa el formato <code>columns</code> y <code>rows</code>. El archivo se procesa en esta página. Los nombres se sustituyen por alias y el primer día se muestra como el 23 de noviembre.</p>
    <input id="sample-file" type="file" accept=".json,application/json"><p id="sample-feedback" class="muted" role="status"></p></div>`,formBack());
}
function useSample(sample,kind) {
  records = sample ? sample.rows.map((row,index)=>({
    ...row,id:10001+index,period:row.category==="Docente"?periods[0]:"",module:"",loan:"",description:"",
    allowed:{edit:true,rooms:true,pause:true,remove:true},
  })) : [...initialRecords];
  rooms = sample ? sample.rooms.map(name=>({ name,sector:"Salas de la muestra",feature:"" })) : baseRooms;
  nextId = sample ? 10001+records.length : 4101+seed.length;
  journal = sample ? [] : [...initialJournal];
  Object.assign(state,{ date:demoDay,scenario:kind,auditQuery:"",auditAction:"",hour:"08:30",until:"10:00",sort:"start",reversed:false });
  if (dialog.open) closeDialog();
  navigate("main");
  if (sample) notice(`${records.length} actividades cargadas.`);
}
async function importSample(input) {
  const file = input.files[0];
  if (!file) return;
  const pending = modalState;
  const status = document.querySelector("#sample-feedback");
  status.textContent = "Leyendo archivo…";
  try {
    const text = await file.text();
    if (modalState!==pending || input.files[0]!==file) return;
    const sample = globalThis.parseLoadSample(JSON.parse(text.replace(/^\uFEFF/,"")),demoDay);
    useSample(sample,"import");
  } catch (error) {
    if (modalState!==pending || input.files[0]!==file) return;
    status.textContent = error instanceof SyntaxError ? "No se pudo leer el archivo como JSON." : error.message;
    input.value = "";
  }
}
function markSelection() {
  for (const input of document.querySelectorAll("[data-select-row]")) {
    input.checked=state.selected.has(Number(input.dataset.selectRow));
    input.closest("tr").classList.toggle("marked",input.checked);
  }
  updateBatchBar();
}
function theme() {
  const root=document.documentElement;
  const dark=root.dataset.theme!=="dark";
  root.dataset.theme=dark?"dark":"light";
  const button=document.querySelector("#theme");
  button.innerHTML=icon(dark?"sun":"moon-stars");
  button.setAttribute("aria-pressed",String(dark));
}
document.addEventListener("pointerdown",event=>{
  if (comboState && !comboState.popup.contains(event.target) && !comboState.input.closest(".ng-select-custom").contains(event.target)) closeCombo();
});
window.addEventListener("resize",closeCombo);
document.addEventListener("scroll",event=>{
  if (comboState && event.target!==comboState.popup) closeCombo();
},true);
document.addEventListener("focusin", event => {
  if (comboState && !comboState.popup.contains(event.target) && !comboState.input.closest(".ng-select-custom").contains(event.target)) closeCombo();
});
document.addEventListener("keydown",event=>{
  const input=event.target;
  if (input.getAttribute("role")!=="combobox") return;
  const key=event.key;
  if (["ArrowDown","ArrowUp","Enter","Escape"].includes(key)) {
    if (!comboState && !key.startsWith("Arrow")) return;
    event.preventDefault();
    event.stopPropagation();
    if (!comboState) return openCombo(input);
    if (key==="Escape") return closeCombo();
    if (key==="Enter") return chooseOption(comboState.index);
    const {popup,options,index}=comboState;
    if (!options.length) return;
    const next=(index+(key==="ArrowDown"?1:-1)+options.length)%options.length;
    popup.querySelectorAll("[role=option]").forEach((option,position)=>option.setAttribute("aria-selected",String(position===next)));
    const option=popup.querySelector(`[data-index="${next}"]`);
    input.setAttribute("aria-activedescendant",option.id);
    option.scrollIntoView({block:"nearest"});
    comboState.index=next;
  }
});
document.addEventListener("input",event=>{
  const input=event.target;
  if (input.getAttribute("role")==="combobox") return openCombo(input,input.value);
  if (input.id==="filter-query" || input.id==="audit-query") {
    state[input.id==="filter-query"?"query":"auditQuery"]=input.value.trim();
    state.selected.clear();
    Object.assign(state,{ page:1,block:"" });
    renderResults();
  } else if (input.id==="r-query") {
    modalState.query=input.value.trim();
    document.querySelector("#r-list").innerHTML=roomPickerList();
  }
});
document.addEventListener("change",event=>{
  const input=event.target;
  switch (input.id) {
    case "sample-file": void importSample(input); return;
    case "filter-date": changeDate(input.value || state.date,"#filter-date"); return;
    case "filter-hour": state.hour=input.value; state.page=1; renderResults(); return;
    case "filter-until": state.until=input.value; state.page=1; renderResults(); return;
    case "select-all":
      for (const visible of document.querySelectorAll("[data-select-row]:not(:disabled)")) {
        const id=Number(visible.dataset.selectRow);
        if (input.checked) state.selected.add(id);
        else state.selected.delete(id);
      }
      markSelection();
      return;
    case "f-recurring":
    case "f-loaned":
      readForm();
      modalState[input.id==="f-recurring"?"recurring":"loaned"]=input.checked;
      if (input.id==="f-loaned"&&!input.checked) modalState.draft.loan="";
      renderActivityForm();
      document.getElementById(input.id).focus();
      return;
    case "f-start":
    case "f-end":
      modalState.draft.module="";
      document.querySelector("#f-module").value="";
      document.querySelector("#f-module").dataset.value="";
      return;
    case "move-origin":
      if (!input.value || input.value<demoDay) { input.value=modalState.origin; return; }
      modalState.origin=input.value;
      modalState.ids=dayRecords(input.value).filter(row=>row.allowed.edit).map(row=>row.id);
      modalState.excluded.clear();
      modalState.replacements.clear();
      modalState.page=1;
      updateMovePreview();
      return;
    case "move-target":
      modalState.target=input.value;
      modalState.replacements.clear();
      modalState.page=1;
      updateMovePreview();
      return;
  }
  if (input.dataset.selectRow) {
    const id=Number(input.dataset.selectRow);
    if (input.checked) state.selected.add(id);
    else state.selected.delete(id);
    markSelection();
  } else if (input.dataset.includeMove) {
    const id=Number(input.dataset.includeMove);
    if (input.checked) modalState.excluded.delete(id);
    else modalState.excluded.add(id);
    updateMovePreview(id);
  } else if (input.dataset.roomChoice) {
    const name=input.dataset.roomChoice;
    if (input.checked) modalState.chosen.add(name);
    else modalState.chosen.delete(name);
    document.querySelector("#r-summary").textContent=[...modalState.chosen].join(", ") || "Ninguna sala seleccionada.";
  }
});
document.addEventListener("submit",event=>{
  if (event.target.id==="activity-form") {
    event.preventDefault();
    reviewForm();
  }
});
document.addEventListener("click",event=>{
  const button=event.target.closest("[data-action]");
  if (!button || button.disabled) return;
  const {action,id,key,view,date,dir,room,index,page}=button.dataset;
  switch(action) {
    case "view": navigate(view); document.querySelector('[aria-current="page"]')?.focus(); break;
    case "back": navigate("main"); document.querySelector('[aria-current="page"]')?.focus(); break;
    case "shift": changeDate(addDays(state.date,Number(dir)*(state.view==="main"&&variant==="week"&&!state.weekFocus?7:1)),`[data-dir="${dir}"]`); break;
    case "today": changeDate(demoDay,'[data-action="today"]'); break;
    case "choose-day": changeDate(date,`[data-date="${date}"]`); break;
    case "week-open": state.weekFocus=true; changeDate(date,'[data-action="week-back"]'); break;
    case "week-back": state.weekFocus=false; changeDate(state.date,`[data-action="choose-day"][data-date="${state.date}"]`); break;
    case "page": state.page=Number(page); renderResults(); focusPager("page",button); break;
    case "clear": clearMainFilters(); state.hour="08:30"; state.until="10:00"; renderWorkspace(); break;
    case "clear-audit": state.auditQuery=""; state.auditAction=""; state.page=1; renderWorkspace(); break;
    case "status": state.status=key; state.page=1; state.selected.clear(); renderResults(); document.querySelector(`[data-action="status"][data-key="${key}"]`)?.focus(); break;
    case "sort": state.reversed=state.sort===key?!state.reversed:false; state.sort=key; state.page=1; renderResults(); document.querySelector(`[data-action="sort"][data-key="${key}"]`)?.focus(); break;
    case "select-filtered": state.selected=new Set(deskRows().filter(row=>row.allowed.edit).map(row=>row.id)); markSelection(); break;
    case "deselect": state.selected.clear(); markSelection(); document.querySelector("#select-all")?.focus(); break;
    case "theme": theme(); break;
    case "scenario": openScenario(); break;
    case "scenario-demo": useSample(null,"demo"); break;
    case "scenario-sample": useSample(globalThis.activityLoadSample,"sample"); break;
    case "combo": {
      const input=document.getElementById(id);
      input.focus();
      if (comboState?.input===input) closeCombo();
      else openCombo(input);
      break;
    }
    case "option": chooseOption(Number(index)); break;
    case "close": closeDialog(); break;
    case "detail": openDetail(id); break;
    case "audit-detail": openAudit(Number(id)); break;
    case "new": openForm(null,room); break;
    case "edit": openForm(id); break;
    case "review-form": reviewForm(); break;
    case "back-form": renderActivityForm(); break;
    case "commit-form": commitForm(); break;
    case "assign": openRoomPicker(id); break;
    case "form-rooms": openRoomPicker(null,true); break;
    case "back-picker": modalState=modalState.form; renderActivityForm(); break;
    case "back-rooms": renderRoomPicker(); break;
    case "review-rooms": reviewRooms(); break;
    case "commit-rooms": commitRooms(); break;
    case "pause": openStatus(id); break;
    case "remove": openStatus(id,true); break;
    case "commit-status": commitStatus(); break;
    case "move": openMove(false); break;
    case "move-selected": openMove(true); break;
    case "move-page": modalState.page=Number(page); updateMovePreview(); focusPager("move-page",button); break;
    case "confirm-page": modalState.confirmPage=Number(page); reviewMove(); focusPager("confirm-page",button); break;
    case "review-move": modalState.confirmPage=1; reviewMove(); break;
    case "back-move": renderMove(); break;
    case "commit-move": commitMove(); break;
  }
});
renderShell();
if (location.hash==="#reprogramar") openMove(false);
if (location.hash==="#carga") useSample(globalThis.activityLoadSample,"sample");


