import type { DeviceSettingsData } from '../types';

export interface Problems {
  teamNumber?: string;
  serverAddress?: string;
  port?: string;
  rootTable?: string;
}

// What would be refused (or silently wrong) if saved now.
export function validateSettings(settings: DeviceSettingsData): Problems {
  const nt = settings.NetworkTables;
  const problems: Problems = {};
  if (nt.Mode === 'team') {
    if (nt.TeamNumber == null || !Number.isInteger(nt.TeamNumber) || nt.TeamNumber < 1 || nt.TeamNumber > 25599) {
      problems.teamNumber = 'Enter your FRC team number (1 to 25599).';
    }
  } else {
    if (!nt.ServerAddress || !nt.ServerAddress.trim()) problems.serverAddress = 'Enter the address of the NetworkTables server.';
    if (nt.Port && (!Number.isInteger(nt.Port) || nt.Port < 1 || nt.Port > 65535)) problems.port = 'A port is 1 to 65535; leave it empty for the default.';
  }
  if (!nt.RootTable.trim()) problems.rootTable = 'The root table needs a name.';
  return problems;
}
