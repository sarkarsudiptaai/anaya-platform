// Slice C operations server actions. The client names an area/section/
// action from the allowlisted registry; paths are resolved here, so a
// tampered client cannot reach an unlisted endpoint.
'use server';

import { opsRequest, type OpsResult } from '@/lib/operations-api';
import {
  buildBody, fillPath, findSection, missingRequired,
  type OpsArea,
} from '@/lib/operations-shared';

export type OpsActionResult = OpsResult & { note?: string };

export async function opsLoadAction(area: OpsArea, sectionId: string,
  lookup: Record<string, string>): Promise<OpsActionResult> {
  const section = findSection(area, sectionId);
  if (!section) return bad('Unknown section.');
  const missing = missingRequired(section.lookupFields ?? [], lookup);
  if (missing.length) return bad(`Enter ${missing.join(', ')} first.`);
  const path = fillPath(section.listPath, lookup);
  if (!path) return bad('Missing lookup value.');
  return opsRequest(path, 'GET');
}

export async function opsCreateAction(area: OpsArea, sectionId: string,
  values: Record<string, string>): Promise<OpsActionResult> {
  const section = findSection(area, sectionId);
  if (!section?.create) return bad('This section has no create step.');
  const missing = missingRequired(section.create.fields, values);
  if (missing.length) return bad(`Fill in: ${missing.join(', ')}.`);
  const path = fillPath(section.create.path, values);
  if (!path) return bad('Missing value for this step.');
  // Fields consumed by the path (e.g. ?period=) are not repeated in body.
  const bodyFields = section.create.fields
    .filter((x) => !section.create!.path.includes(`{${x.name}}`));
  const result = await opsRequest(path, 'POST',
    buildBody(bodyFields, values));
  return { ...result, note: result.ok ? `${section.create.label} — done.` : undefined };
}

export async function opsRowAction(area: OpsArea, sectionId: string,
  actionId: string, row: Record<string, unknown>,
  values: Record<string, string>): Promise<OpsActionResult> {
  const section = findSection(area, sectionId);
  const action = section?.actions?.find((a) => a.id === actionId);
  if (!section || !action) return bad('Unknown action.');
  const missing = missingRequired(action.fields ?? [], values);
  if (missing.length) return bad(`Fill in: ${missing.join(', ')}.`);
  const path = fillPath(action.path, {
    ...values,
    id: String(row.id ?? row.daySessionId ?? ''),
    code: String(row.code ?? row.serialNumber ?? ''),
    daySessionId: String(row.daySessionId ?? values.daySessionId ?? ''),
  });
  if (!path) return bad('This row is missing the id/code the step needs.');
  const bodyFields = (action.fields ?? [])
    .filter((x) => !action.path.includes(`{${x.name}}`));
  const result = await opsRequest(path, action.method,
    buildBody(bodyFields, values, row, action.fromRow));
  return { ...result, note: result.ok ? `${action.label} — done.` : undefined };
}

function bad(error: string): OpsActionResult {
  return { ok: false, status: 400, data: null, kind: 'error', error };
}
