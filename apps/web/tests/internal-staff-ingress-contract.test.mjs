import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const repo = new URL('../../../', import.meta.url);
const read = path => readFileSync(new URL(path, repo), 'utf8');
function command(text) {
  return text.split(/^  admin-auth:\s*$/m)[1].match(/^    command:.*\n((?:      - .*\n)+)/m)[1].trimEnd().split('\n').map(s => s.trim());
}
test('optional scoped ingress adds only exact client role; base remains platform-admin', () => {
  const base = read('deploy/compose.release.yaml');
  const overlay = read('deploy/compose.internal-staff-ingress.yaml');
  assert.match(overlay, /command: !override/);
  assert.deepEqual(command(overlay).filter(x => x !== '- --allowed-role=charkhoone-api:internal-staff'), command(base));
  assert.equal(command(overlay).filter(x => x.startsWith('- --allowed-role=')).length, 2);
  assert.equal(command(base).filter(x => x.startsWith('- --allowed-role=')).length, 1);
  assert.match(overlay, /InternalStaffRegistry__ScopedIssuerRoleRequired: "true"/);
  assert.match(overlay, /CHARKHOONE_ADMIN_SCOPED_ACCESS_ENABLED: "true"/);
  assert.match(overlay, /CHARKHOONE_ADMIN_PREVIEW_MODE: "false"/);
  assert.doesNotMatch(overlay, /RuntimeEnabled|Permission[s]?Enabled/);
});
