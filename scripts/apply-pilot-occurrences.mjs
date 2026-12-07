import { createReadStream } from 'node:fs';
import { createInterface } from 'node:readline';
import { pathToFileURL } from 'node:url';

const sources = new Set(['courses', 'reservations']);

export async function readEvents(file, consume) {
  const lines = createInterface({ input: createReadStream(file, { encoding: 'utf8' }), crlfDelay: Infinity });
  let lineNumber = 0;
  for await (const line of lines) {
    lineNumber++;
    if (!line.trim()) continue;
    let event;
    try { event = JSON.parse(line); }
    catch { throw new Error(`JSON inválido en la línea ${lineNumber}.`); }
    if (!sources.has(event?.source) || typeof event.key !== 'string'
      || !/^[a-zA-Z0-9._:-]{1,150}$/.test(event.key)
      || !Number.isSafeInteger(event.revision) || event.revision <= 0
      || typeof event.cancelled !== 'boolean'
      || (event.cancelled ? event.data != null : typeof event.data !== 'object' || event.data === null || Array.isArray(event.data)))
      throw new Error(`Evento inválido en la línea ${lineNumber}.`);
    await consume(event, lineNumber);
  }
}

async function run(args) {
  if (args[0] === '--help' || !args.length) {
    console.log('Uso: node scripts/apply-pilot-occurrences.mjs <eventos.jsonl> [--apply]');
    return;
  }
  if (args.length > 2 || (args.length === 2 && args[1] !== '--apply'))
    throw new Error('Parámetros inválidos.');

  let count = 0;
  await readEvents(args[0], () => { count++; });
  console.log(`Eventos validados: ${count}.`);
  if (args[1] !== '--apply' || !count) return;

  const base = new URL(process.env.SAD_ACTIVITIES_PILOT_URL ?? '');
  if (base.protocol !== 'https:' || base.username || base.password || base.search || base.hash || base.pathname !== '/')
    throw new Error('La URL del piloto debe ser un origen HTTPS.');
  const init = { redirect: 'error', signal: AbortSignal.timeout(15_000) };
  const check = await fetch(new URL('/api/config/keycloak', base), init);
  if (!check.ok || (await check.json()).activitiesPilot?.writes !== true)
    throw new Error('El destino no tiene la escritura del piloto habilitada.');

  await readEvents(args[0], async ({ source, ...body }, line) => {
    const token = process.env[`SAD_ACTIVITIES_${source.toUpperCase()}_PILOT_TOKEN`];
    if (!token?.trim()) throw new Error(`Falta la credencial del origen para la línea ${line}.`);
    const result = await fetch(new URL(`/api/activities/dedicated/integrations/${source}`, base), {
      method: 'PUT', redirect: 'error', signal: AbortSignal.timeout(20_000),
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
      body: JSON.stringify(body),
    });
    if (!result.ok) throw new Error(`Línea ${line} rechazada por el piloto con estado ${result.status}.`);
  });
  console.log('Eventos procesados. Las revisiones ya registradas se conservaron.');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try { await run(process.argv.slice(2)); }
  catch (error) {
    console.error(error instanceof Error ? error.message : 'El envío de eventos falló.');
    process.exitCode = 1;
  }
}
