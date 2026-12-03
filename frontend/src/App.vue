<script setup>
import { computed, nextTick, ref, watch } from 'vue'
import ProjectsDialog from './components/ProjectsDialog.vue'
import ConceptualModelStep from './views/ConceptualModelStep.vue'
import ErldStep from './views/ErldStep.vue'
import DdlStep from './views/DdlStep.vue'
import ErlqStep from './views/ErlqStep.vue'

const text = ref('')
const conceptual = ref(null) // step 1 result
const erld = ref(null) // step 2 result
const ddl = ref(null) // step 3 result
const query = ref('') // step 4 query text
const step = ref('conceptual')

// Saved projects: the open one { id, name, number } and the layout of its diagram.
const project = ref(null)
const positions = ref(null)
const dialog = ref(null) // 'save' | 'open'
const conceptualStep = ref(null)
let restoring = false
// Opening a project or starting a new one remounts the steps, so none keeps state of the previous work.
const session = ref(0)

// A new conceptual model (generated, or a chat proposal accepted) invalidates the ERLD generated from the previous
// one – not when a project is opened, and not when only the chat or the sentences change.
watch(() => conceptual.value?.model, () => {
  if (restoring) return
  erld.value = null
  ddl.value = null
  positions.value = null
  if (!conceptual.value) step.value = 'conceptual'
})

const STATE_FORMAT = 'texter-project'

/** Everything needed to come back to this work. */
function currentState() {
  return {
    format: STATE_FORMAT,
    formatVersion: 1,
    step: step.value,
    text: text.value,
    conceptual: conceptual.value,
    positions: conceptual.value ? conceptualStep.value?.positions() ?? null : null,
    erld: erld.value,
    ddl: ddl.value,
    query: query.value
  }
}

async function opened(version) {
  const s = version.state ?? {}
  restoring = true
  text.value = s.text ?? ''
  positions.value = s.positions ?? null
  conceptual.value = s.conceptual ?? null
  erld.value = s.erld ?? null
  ddl.value = s.ddl ?? null
  query.value = s.query ?? ''
  project.value = { id: version.projectId, name: version.name, number: version.number }
  dialog.value = null
  session.value++
  await nextTick()
  restoring = false
  // Back to the step the work was saved in, if its input is there.
  const target = steps.value.find((x) => x.id === s.step)
  step.value = target?.enabled ? target.id : 'conceptual'
}

/** Step 2 appended sentences for the elements added in ERLD: the text and its sentences, not the extracted model. */
function textExtended({ text: newText, sentences }) {
  text.value = newText
  conceptual.value.sentences = sentences
}

function saved(version) {
  project.value = { id: version.projectId, name: version.name, number: version.number }
  dialog.value = null
}

function newProject() {
  if (!window.confirm('Start a new project? Unsaved changes of the current one are lost.')) return
  restoring = true
  text.value = ''
  conceptual.value = erld.value = ddl.value = positions.value = null
  query.value = ''
  project.value = null
  step.value = 'conceptual'
  session.value++
  nextTick(() => (restoring = false))
}

const steps = computed(() => [
  { id: 'conceptual', label: '1. Conceptual model', enabled: true },
  { id: 'erld', label: '2. ERLD', enabled: !!conceptual.value },
  { id: 'ddl', label: '3. DDL', enabled: !!erld.value?.code },
  { id: 'erlq', label: '4. ERLQ', enabled: !!ddl.value?.sql }
])
</script>

<template>
  <div class="app">
    <header>
      <h1>TEXTER</h1>
      <nav>
        <button
          v-for="s in steps"
          :key="s.id"
          :class="{ current: s.id === step }"
          :disabled="!s.enabled"
          @click="step = s.id"
        >
          {{ s.label }}
        </button>
      </nav>
      <span class="spacer" />
      <span v-if="project" class="project" :title="'Saved project, version ' + project.number">{{ project.name }} <span class="muted">v{{ project.number }}</span></span>
      <button @click="newProject">New</button>
      <button @click="dialog = 'open'">Open…</button>
      <button class="primary" :disabled="!text.trim()" @click="dialog = 'save'">Save…</button>
    </header>

    <ProjectsDialog
      v-if="dialog"
      :mode="dialog"
      :current="project"
      :get-state="currentState"
      @close="dialog = null"
      @opened="opened"
      @saved="saved"
    />

    <ConceptualModelStep
      v-show="step === 'conceptual'"
      ref="conceptualStep"
      v-model:text="text"
      v-model:result="conceptual"
      :positions="positions"
    />
    <ErldStep :key="'erld' + session" v-if="step === 'erld' && conceptual" v-model:erld="erld" :text="text" :conceptual="conceptual" :layout="() => conceptualStep?.positions() ?? positions" @text-extended="textExtended" />
    <DdlStep :key="'ddl' + session" v-if="step === 'ddl' && erld?.code" v-model:ddl="ddl" :text="text" :conceptual="conceptual" :erld-code="erld.code" />
    <ErlqStep
      :key="'erlq' + session"
      v-if="step === 'erlq' && ddl?.sql"
      v-model:query="query"
      :text="text"
      :erld-code="ddl.erldCode"
      :created-database="ddl.deployed?.database ?? null"
      :created-mongo-database="ddl.mongo?.deployed?.database ?? null"
      :initial-store="ddl.store ?? 'sqlserver'"
    />
  </div>
</template>

<style scoped>
.app {
  display: flex;
  flex-direction: column;
  height: 100vh;
}
header {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 24px;
  padding: 10px 20px;
  border-bottom: 1px solid var(--border);
  background: white;
}
h1 {
  margin: 0;
  font-size: 20px;
  letter-spacing: 2px;
}
nav {
  display: flex;
  gap: 4px;
}
.spacer {
  flex: 1;
}
.project {
  font-weight: 600;
  font-size: 14px;
}
.muted {
  color: var(--muted);
  font-weight: 400;
}
nav button.current {
  background: var(--accent);
  border-color: var(--accent);
  color: white;
}
</style>
