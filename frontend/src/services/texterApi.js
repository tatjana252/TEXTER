async function request(method, url, body) {
  const response = await fetch(url, {
    method,
    headers: body === undefined ? {} : { 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body)
  })
  const data = await response.json().catch(() => null)
  if (!response.ok) {
    throw new Error(data?.detail ?? data?.title ?? `Request failed (${response.status})`)
  }
  return data
}

const post = (url, body) => request('POST', url, body)

let heuristicsPromise = null

export const texterApi = {
  /** Requirements text -> { model, diagram, sentences, notes } */
  extractConceptualModel: (text, runs = 1) => post('/api/conceptualmodel/extract', { text, runs }),

  /** Chat: the modeler's message -> proposal { messageId, reply, model, diagram, changes, errors } */
  refineModel: (model, sentences, history, message, focus = null) =>
    post('/api/conceptualmodel/refine', { model, sentences, history, message, focus }),

  /** Conceptual model -> { code, errors } */
  generateErld: (model, modelName, includeAttribution) =>
    post('/api/erld/generate', { model, modelName, includeAttribution }),

  /** ERLD source -> { code, errors } */
  validateErld: (code) => post('/api/erld/validate', { code }),

  /** (Edited) ERLD -> { model, diagram, errors }; unchanged elements keep the attribution of the extracted model */
  erldDiagram: (code, model, sentences) => post('/api/erld/diagram', { code, model, sentences }),

  /**
   * Elements added or changed in ERLD -> template sentences appended to the requirements.
   * { code (with @source on them), text, sentences, added: [{ id, text, elements }] }
   */
  verbalizeErld: (code, model, sentences, text) => post('/api/erld/verbalize', { code, model, sentences, text }),

  /** ERLD source -> { sql, errors, warnings } (SQL Server DDL) */
  generateSqlServerDdl: (code, includeAttribution, dropExisting) =>
    post('/api/ddl/sqlserver', { code, includeAttribution, dropExisting }),

  /** ERLD source -> MongoDB schema: { script, notEnforced, errors, warnings } */
  generateMongoSchema: (code, dropExisting) => post('/api/ddl/mongodb', { code, dropExisting }),

  /** Creates the MongoDB database's collections and indexes: { database, server, created, tables, error } */
  deployMongoSchema: (code, database, dropExisting) => post('/api/ddl/mongodb/deploy', { code, database, dropExisting }),

  /** Creates the database (if needed) on SQL Server and runs the DDL: { database, server, created, tables, error } */
  deploySqlServerDdl: (code, database, includeAttribution, dropExisting) =>
    post('/api/ddl/deploy', { code, database, includeAttribution, dropExisting }),

  // Step 4. store: 'sqlserver' or 'mongodb'; database: the one created in step 3, or null for a temporary one.

  /** The database to query: { server, database, tables: [{ name, rows }], examples } */
  erlqDatabase: (code, store, database) => post('/api/erlq/database', { code, store, database }),

  /** LLM sample data loaded into the database (replacing its rows / documents): { tables, rejected } */
  erlqSampleData: (code, store, requirements, database) => post('/api/erlq/sample-data', { code, store, requirements, database }),

  /** A question in natural language -> { erlq, explanation, attempts, run: { sql, columns, rows, truncated, errors, executionError } } */
  erlqAsk: (code, store, question, database) => post('/api/erlq/ask', { code, store, question, database }),

  /** ERLQ query -> { sql (T-SQL or the pipeline), columns, rows, truncated, errors, executionError } */
  erlqRun: (code, store, query, database) => post('/api/erlq/run', { code, store, query, database }),

  /** Rows of one table / documents of one collection: { columns, rows, truncated } */
  erlqTable: (code, store, table, database) => post('/api/erlq/table', { code, store, table, database }),

  // Saved projects (MongoDB). A version is { projectId, name, number, savedAt, comment, state }.

  /** [{ id, name, createdAt, updatedAt, versions }], most recently saved first */
  /** The modeling heuristics [{ code, group, text }] (cached: they come from the extraction prompt). */
  heuristics: () => (heuristicsPromise ??= request('GET', '/api/conceptualmodel/heuristics')),

  listProjects: () => request('GET', '/api/projects'),

  /** { id, name, createdAt, updatedAt, versions: [{ number, savedAt, comment }] } */
  getProject: (id) => request('GET', `/api/projects/${encodeURIComponent(id)}`),

  /** The latest version (or the given number), with its state */
  openProject: (id, version) =>
    request('GET', `/api/projects/${encodeURIComponent(id)}/state${version ? `?version=${version}` : ''}`),

  /** A new project with the state as its version 1 */
  createProject: (name, state, comment) => post('/api/projects', { name, state, comment }),

  /** The state as the project's next version */
  saveProject: (id, state, comment) => post(`/api/projects/${encodeURIComponent(id)}/versions`, { state, comment }),

  renameProject: (id, name) => request('PUT', `/api/projects/${encodeURIComponent(id)}/name`, { name }),

  deleteProject: (id) => request('DELETE', `/api/projects/${encodeURIComponent(id)}`)
}
