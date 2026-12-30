// Server-only DPDP centre storage: tenant platform settings
// (category DPDP) — tenant-scoped, audited, permission-gated
// (platform.config.read / platform.config.manage), same pattern as
// onboarding server state. Registers are JSON values; a dedicated
// privacy service is backlog if volume outgrows settings.
import 'server-only';

import { listSettings, upsertSetting } from './platform-api';
import {
  EMPTY_DPDP_PROFILE, parseJsonArray,
  type BreachRecord, type DpdpProfile, type ProcessorRecord,
  type RightsRequest,
} from './dpdp-shared';

export type DpdpState = {
  live: boolean; kind: string;
  profile: DpdpProfile;
  rights: RightsRequest[];
  breaches: BreachRecord[];
  processors: ProcessorRecord[];
};

const save = (key: string, value: unknown, description: string) =>
  upsertSetting({
    key, category: 'DPDP', valueType: 'JSON',
    value: JSON.stringify(value), storeId: null, isFeatureFlag: false,
    description,
  });

export async function getDpdpState(): Promise<DpdpState> {
  const result = await listSettings('DPDP');
  if (!result.live || !result.data)
    return {
      live: false, kind: result.kind, profile: EMPTY_DPDP_PROFILE,
      rights: [], breaches: [], processors: [],
    };
  const byKey = new Map(result.data.items.map((s) => [s.key, s.value]));
  let profile = EMPTY_DPDP_PROFILE;
  try {
    profile = { ...EMPTY_DPDP_PROFILE,
      ...(JSON.parse(byKey.get('dpdp.profile') ?? '{}') as Partial<DpdpProfile>) };
  } catch { profile = EMPTY_DPDP_PROFILE; }
  return {
    live: true, kind: 'live', profile,
    rights: parseJsonArray<RightsRequest>(byKey.get('dpdp.rightsRequests')),
    breaches: parseJsonArray<BreachRecord>(byKey.get('dpdp.breachRegister')),
    processors: parseJsonArray<ProcessorRecord>(byKey.get('dpdp.processors')),
  };
}

export const saveDpdpProfile = (p: DpdpProfile) =>
  save('dpdp.profile', p, 'DPDP privacy profile: notice, purposes, retention');
export const saveRightsRequests = (r: RightsRequest[]) =>
  save('dpdp.rightsRequests', r, 'DPDP data-principal rights/grievance register');
export const saveBreachRegister = (b: BreachRecord[]) =>
  save('dpdp.breachRegister', b, 'DPDP personal-data breach register');
export const saveProcessors = (p: ProcessorRecord[]) =>
  save('dpdp.processors', p, 'DPDP data-processor register');
