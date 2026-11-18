import { signInAs } from '../support/auth';
import { choose, expect, runId, test, unique } from '../support/fixtures';

// Admin › Organisation and Admin › Users (ADR-009, ADR-012): the tree, positions, assignments, and an account that is
// switched off and on again.

test('admin builds a sub-department with a position and assigns a person to it', async ({ as }) => {
  const admin = await as('admin');
  const department = unique('Field Services');
  const code = `FS${runId}`.slice(0, 16);
  const position = unique('Field Technician');

  await admin.goto('/admin/organisation');
  await admin.getByRole('button', { name: 'New department' }).click();
  const newDepartment = admin.getByRole('dialog', { name: 'New department' });
  await newDepartment.getByLabel('Code').fill(code);
  await newDepartment.getByLabel('Name').fill(department);
  await choose(admin, 'Parent department', /^Information Technology/);
  await newDepartment.getByRole('button', { name: 'Create' }).click();
  await expect(newDepartment).toBeHidden();

  // The new department sits under IT in the tree, selected, with its own panel
  const tree = admin.getByRole('tree', { name: 'Departments' });
  await expect(tree.getByRole('treeitem', { name: /^Information Technology/ }).getByRole('treeitem', { name: department })).toBeVisible();
  await expect(admin.getByRole('heading', { name: department })).toBeVisible();

  await admin.getByRole('button', { name: 'New position' }).click();
  const newPosition = admin.getByRole('dialog', { name: 'New position' });
  await newPosition.getByLabel('Title').fill(position);
  await newPosition.getByLabel('Rank').fill('10');
  await choose(admin, 'Reports to', /Infra Team Lead/);
  await newPosition.getByRole('button', { name: 'Create' }).click();
  await expect(admin.getByLabel(`Positions in ${department}`)).toContainText(position);

  // frank takes the new position as a second one
  await admin.goto('/admin/users');
  await admin.getByRole('grid', { name: 'Users' }).getByRole('row').filter({ hasText: 'Frank' }).first().click();
  await expect(admin.getByRole('heading', { level: 1 })).toContainText('Frank');
  await admin.getByRole('button', { name: 'Assign position' }).click();
  await choose(admin, 'Position', new RegExp(position));
  await admin.getByRole('dialog').getByRole('button', { name: 'Assign' }).click();
  const current = admin.getByLabel('Current positions');
  await expect(current).toContainText(position);
});

test('admin deactivates an account (the person is locked out) and reactivates it (they are back)', async ({ as, browser, baseURL, ignoreHTTPSErrors }) => {
  const admin = await as('admin');
  await admin.goto('/admin/users');
  await admin.getByRole('grid', { name: 'Users' }).getByRole('row').filter({ hasText: 'Carol' }).first().click();
  await expect(admin.getByRole('heading', { level: 1 })).toContainText('Carol');
  const userUrl = admin.url();

  await admin.getByRole('button', { name: 'Deactivate' }).click();
  const deactivate = admin.getByRole('dialog');
  await deactivate.getByLabel('Reason').fill(`Long leave (${runId}).`);
  await deactivate.getByRole('button', { name: 'Deactivate' }).click();
  await expect(deactivate).toBeHidden();
  await expect(admin.getByRole('button', { name: 'Reactivate' })).toBeVisible(); // the page now offers the way back

  try {
    // carol signs in: Keycloak still lets her (ADR-012), ForgeSuite doesn't
    const context = await browser.newContext({ baseURL, ignoreHTTPSErrors });
    const carol = await context.newPage();
    await carol.goto('/');
    await carol.getByRole('main').getByRole('button', { name: 'Sign in' }).click();
    await carol.locator('#username').fill('carol');
    await carol.locator('#password').fill('ForgeSuite-Demo-1');
    await carol.locator('#kc-login').click();
    await expect(carol).toHaveURL(/\/account\/closed$/);
    await context.close();
  } finally {
    // Always switch her back on: other runs and people use carol
    await admin.goto(userUrl);
    await admin.getByRole('button', { name: 'Reactivate' }).click();
    await admin.getByRole('dialog').getByRole('button', { name: 'Reactivate' }).click();
    await expect(admin.getByRole('button', { name: 'Deactivate' })).toBeVisible();
  }

  const carolAgain = await browser.newContext({ baseURL, ignoreHTTPSErrors });
  const page = await carolAgain.newPage();
  await signInAs(page, 'carol');
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Carol');
  await carolAgain.close();
});
