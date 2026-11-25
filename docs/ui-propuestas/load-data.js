(function () {
  const required = ["Tipo","Titulo","Dia","Inicio","Termino","Categoria","Suspendida","Publicar"];
  const normalize = value => String(value ?? "").trim();
  function sourceDate(value) {
    const match = value.match(/^(\d\d)\/(\d\d)\/(\d{4})$/);
    const iso = match ? `${match[3]}-${match[2]}-${match[1]}` : value;
    const date = new Date(iso + "T00:00:00Z");
    return /^\d{4}-\d\d-\d\d$/.test(iso) && Number.isFinite(+date) && date.toISOString().slice(0,10) === iso ? iso : "";
  }
  function time(value) {
    const parts = value.match(/^(\d{1,2}):(\d{2})(?::00)?$/);
    return parts && Number(parts[1]) < 24 && Number(parts[2]) < 60 ? parts[1].padStart(2,"0") + ":" + parts[2] : "";
  }
  function aliased(map, source, prefix) {
    if (!source) return "";
    if (!map.has(source)) map.set(source, prefix + String(map.size + 1).padStart(3,"0"));
    return map.get(source);
  }
  function parseLoadSample(file, demoDate) {
    if (!Array.isArray(file?.columns) || !Array.isArray(file.rows) || !file.rows.length) {
      throw new Error("El archivo debe contener columns y rows, con al menos una actividad.");
    }
    const fields = new Map(file.columns.map((name,index) => [normalize(name),index]));
    const missing = required.filter(name => !fields.has(name));
    if (missing.length) throw new Error("Faltan columnas: " + missing.join(", ") + ".");
    const dates = file.rows.map((row,index) => {
      const date = Array.isArray(row) && sourceDate(normalize(row[fields.get("Dia")]));
      if (!date) throw new Error(`La fila ${index + 1} tiene una fecha inválida.`);
      return date;
    });
    const startDate = [...dates].sort()[0];
    const aliases = { titles:new Map(), courses:new Map(), people:new Map(), rooms:new Map(), sections:new Map() };
    const flag = value => /^(1|true|s[ií])$/i.test(value);
    const activityRows = file.rows.map((row,index) => {
      const get = name => normalize(row[fields.get(name)]);
      const start = time(get("Inicio"));
      const end = time(get("Termino"));
      if (!start || !end || start >= end) throw new Error(`La fila ${index + 1} tiene un horario inválido.`);
      const offset = (Date.parse(dates[index]) - Date.parse(startDate)) / 86400000;
      const date = new Date(Date.parse(demoDate) + offset * 86400000).toISOString().slice(0,10);
      const category = /^(docencia|docente)$/i.test(get("Categoria")) ? "Docente" : "No docente";
      const knownTypes = { "CÁTEDRA":"Cátedra", "AYUDANTÍA":"Ayudantía", "DEFENSA TESIS":"Defensa de tesis", "EVALUACIÓN RECUPERATIVA":"Evaluación recuperativa", "LABORATORIO":"Laboratorio", "EVALUACIÓN":"Evaluación", "TALLER":"Taller", "REUNIÓN":"Reunión", "CHARLA":"Charla", "EVENTO":"Evento", "PRÉSTAMO":"Préstamo" };
      const type = knownTypes[get("Tipo").toUpperCase()] || "Otra actividad";
      const locations = (get("UbicacionDelimitada") || get("Salas") || get("Ubicacion")).split(/[,;|]/).map(normalize).filter(Boolean);
      return {
        date,start,end,category,type,
        title:aliased(aliases.titles,get("Titulo") || String(index + 1),"Actividad "),
        course:aliased(aliases.courses,get("Cod_Catedra") || get("Curso"),"Curso "),
        person:aliased(aliases.people,get("Profesor"),"Responsable "),
        section:aliased(aliases.sections,get("Cod_Seccion"),""),
        school:category==="Docente" ? get("TipoAlumnoPostgrado") ? "Postgrado" : "Pregrado" : "",
        rooms:[...new Set(locations.map(name=>aliased(aliases.rooms,name,"Sala ")))],
        published:flag(get("Publicar")),paused:flag(get("Suspendida")),
      };
    });
    return { rows:activityRows, rooms:[...aliases.rooms.values()] };
  }
  if (typeof module === "object" && module.exports) module.exports = parseLoadSample;
  else globalThis.parseLoadSample = parseLoadSample;
})();

