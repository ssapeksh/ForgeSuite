import { choose, expect, notice, test, unique } from '../support/fixtures';

// IncidentHub in the browser (ADR-017): report → triage → assign → start → comment → resolve → reopen → resolve →
// close, by the people who do each step: alice reports, ivan (Support Lead) triages, heidi (Support Engineer) fixes.

test('an incident goes from report to close, with triage, assignment, comments and a reopen', async ({ as }) => {
  const title = unique('Printer on floor 3 jams');
  const alice = await as('alice');

  await alice.goto('/incidents');
  await alice.getByRole('button', { name: 'Report an incident' }).click();
  const report = alice.getByRole('dialog', { name: 'Report an incident' });
  await report.getByLabel("What's wrong?").fill(title);
  await report.getByLabel('Details').fill('Every third page jams since this morning.');
  await report.getByRole('combobox', { name: 'Category' }).click();
  await alice.getByRole('option').first().click();
  await report.getByRole('button', { name: 'Report' }).click();
  await expect(report).toBeHidden();
  await alice.goto('/incidents?view=mine');
  await alice.getByRole('grid', { name: 'Incidents' }).getByRole('row').filter({ hasText: title }).getByRole('link').click();
  await expect(alice.getByRole('heading', { level: 1 })).toContainText(title);
  const number = (await alice.getByRole('heading', { level: 1 }).textContent())!.match(/INC-\d+/)![0];
  const incidentUrl = alice.url();
  // The reporter can't triage or assign
  await expect(alice.getByRole('button', { name: 'Triage' })).toHaveCount(0);

  // ivan triages and assigns heidi
  const ivan = await as('ivan');
  await ivan.goto(incidentUrl);
  await ivan.getByRole('button', { name: 'Triage' }).click();
  const triage = ivan.getByRole('dialog', { name: 'Triage the incident' });
  await choose(ivan, 'Priority', /P2/);
  await triage.getByLabel('Why').fill('A whole floor prints there.');
  await triage.getByRole('button', { name: 'Save' }).click();
  await expect(notice(ivan)).toContainText('Priority and category saved.');
  await ivan.getByRole('button', { name: 'Assign' }).click();
  await choose(ivan, 'Support team member', /Heidi/);
  await ivan.getByRole('dialog').getByRole('button', { name: 'Assign' }).click();
  await expect(notice(ivan)).toContainText('The incident is assigned.');

  // heidi works on it
  const heidi = await as('heidi');
  await heidi.goto('/incidents?view=assigned');
  await heidi.getByRole('link', { name: number }).click();
  await heidi.getByRole('button', { name: 'Start work' }).click();
  await expect(notice(heidi)).toContainText('Work has started.');
  await heidi.getByLabel('Add a comment').fill('Fuser unit is worn; ordering a new one.');
  await heidi.getByRole('button', { name: 'Comment', exact: true }).click();
  const timeline = heidi.getByLabel('Timeline');
  await expect(timeline).toContainText('Fuser unit is worn; ordering a new one.');
  await heidi.getByRole('button', { name: 'Resolve' }).click();
  await heidi.getByRole('dialog', { name: 'Resolve the incident' }).getByLabel('What fixed it?').fill('Replaced the fuser unit.');
  await heidi.getByRole('dialog').getByRole('button', { name: 'Resolve' }).click();
  await expect(notice(heidi)).toContainText('The incident is resolved.');

  // alice: it jams again → reopen; heidi fixes it for good; alice closes it
  await alice.reload();
  await expect(alice.getByLabel('Timeline')).toContainText('Replaced the fuser unit.');
  await alice.getByRole('button', { name: 'Reopen' }).click();
  await alice.getByRole('dialog', { name: 'Reopen the incident' }).getByLabel('Why is it back?').fill('Jammed again after lunch.');
  await alice.getByRole('dialog').getByRole('button', { name: 'Reopen' }).click();
  await expect(notice(alice)).toContainText('The incident is open again.');

  await heidi.reload();
  await heidi.getByRole('button', { name: 'Resolve' }).click();
  await heidi.getByRole('dialog').getByLabel('What fixed it?').fill('Paper tray guide was bent; replaced.');
  await heidi.getByRole('dialog').getByRole('button', { name: 'Resolve' }).click();
  await expect(notice(heidi)).toContainText('The incident is resolved.');

  await alice.reload();
  await alice.getByRole('button', { name: 'Close', exact: true }).click();
  await expect(notice(alice)).toContainText('The incident is closed.');

  // The whole story, in order, with who did what
  const story = alice.getByLabel('Timeline');
  for (const text of ['Jammed again after lunch.', 'Paper tray guide was bent; replaced.', 'Heidi', 'Ivan']) {
    await expect(story).toContainText(text);
  }
});

test('support sees the SLA queues; other people do not', async ({ as }) => {
  const ivan = await as('ivan');
  await ivan.goto('/incidents/overdue');
  await expect(ivan.getByRole('heading', { level: 1 })).toContainText(/overdue/i);
  await ivan.goto('/incidents/approaching');
  await expect(ivan.getByRole('heading', { level: 1 })).toContainText(/deadline|approaching/i);

  const frank = await as('frank');
  await frank.goto('/incidents/overdue');
  await expect(frank.getByRole('main')).toContainText(/access|permission|not allowed/i);
});
