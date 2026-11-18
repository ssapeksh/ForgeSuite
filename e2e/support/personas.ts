/**
 * The demo people (deploy/keycloak/forgesuite-realm.json + DemoOrganizationSeeder): one password for all.
 * Who reports to whom matters for approvals: alice → bob (Infra Team Lead), erin heads Finance.
 */
export const DemoPassword = 'ForgeSuite-Demo-1';

export const Personas = {
  alice: { username: 'alice', name: 'Alice', role: 'Requester', note: 'Infra Engineer; reports to bob' },
  bob: { username: 'bob', name: 'Bob', role: 'Requester', note: 'Infra Team Lead; approves alice' },
  carol: { username: 'carol', name: 'Carol', role: 'Requester', note: 'IT Manager' },
  dave: { username: 'dave', name: 'Dave', role: 'Requester', note: 'Head of IT' },
  erin: { username: 'erin', name: 'Erin', role: 'Requester', note: 'Head of Finance' },
  frank: { username: 'frank', name: 'Frank', role: 'Requester', note: 'Finance' },
  grace: { username: 'grace', name: 'Grace', role: 'InventoryOperator', note: 'Warehouse Operator' },
  heidi: { username: 'heidi', name: 'Heidi', role: 'Requester', note: 'Support Engineer (IT-SUP)' },
  ivan: { username: 'ivan', name: 'Ivan', role: 'Requester', note: 'Support Lead (IT-SUP)' },
  admin: { username: 'admin', name: 'Admin', role: 'Admin', note: 'everything' },
} as const;

export type Persona = keyof typeof Personas;
