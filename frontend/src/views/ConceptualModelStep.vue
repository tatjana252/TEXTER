<script setup>
import { computed, ref } from 'vue'
import RequirementsText from '../components/RequirementsText.vue'
import ErDiagram from '../components/ErDiagram.vue'
import ConfidenceLegend from '../components/ConfidenceLegend.vue'
import ElementDetails from '../components/ElementDetails.vue'
import ModelChat from '../components/ModelChat.vue'
import { texterApi } from '../services/texterApi'
import { LIBRARY_SAMPLE } from '../samples'

const text = defineModel('text', { type: String, required: true })
/** { model, diagram, sentences, notes, chat: [{ role, id, text, status, changes, errors }] } */
const result = defineModel('result', { type: Object, default: null })
const props = defineProps({
  /** Saved diagram layout { key: [x, y] } of an opened project */
  positions: { type: Object, default: null }
})

defineExpose({ positions: () => diagramRef.value?.positions() ?? null })

const loading = ref(false)
// Several runs merged by majority vote (self-consistency); remembered in this browser.
const runs = ref(readRuns())

function readRuns() {
  try {
    return Number(localStorage.getItem('texter.runs')) === 3 ? 3 : 1
  } catch {
    return 1
  }
}

function setRuns(value) {
  runs.value = value
  try {
    localStorage.setItem('texter.runs', String(value))
  } catch {
    // not remembered
  }
}
const error = ref('')
const hovered = ref(null)
const selected = ref(null)
const diagramRef = ref(null)

const isViewing = computed(() => result.value !== null)
const active = computed(() => hovered.value ?? selected.value)

// Chat: the modeler's message -> a proposal (model + diagram), shown on the diagram until accepted or discarded.
const proposal = ref(null) // { messageId, reply, model, diagram, changes, errors }
const thinking = ref(false)
const chatError = ref('')
// Layout the diagram keeps across a proposal (and after accepting it); null = the saved or automatic layout.
const layout = ref(null)
const shown = computed(() => proposal.value?.diagram ?? result.value?.diagram)
const chat = computed(() => result.value?.chat ?? [])

async function send(message) {
  thinking.value = true
  chatError.value = ''
  const history = chat.value.map((m) => ({
    role: m.role,
    id: m.id ?? null,
    text: m.role === 'assistant' && m.status ? `${m.text} (proposal ${m.status})` : m.text
  }))
  // "Why is this ...?" – the selected element is what "this" means.
  const s = selected.value
  const focus = s?.text ? `${s.category ?? 'element'} ${s.text}` : null
  try {
    const answer = await texterApi.refineModel(result.value.model, result.value.sentences, history, message, focus)
    layout.value = diagramRef.value?.positions() ?? null
    result.value = {
      ...result.value,
      chat: [
        ...chat.value,
        { role: 'user', id: answer.messageId, text: message },
        // No changes: an answer to a question (or a request that could not be carried out) – nothing to accept.
        answer.changes.length
          ? { role: 'assistant', text: answer.reply, status: 'proposed', changes: answer.changes, errors: answer.errors }
          : { role: 'assistant', text: answer.reply, errors: answer.errors }
      ]
    }
    proposal.value = answer.changes.length ? answer : null
  } catch (e) {
    chatError.value = e.message
  } finally {
    thinking.value = false
  }
}

/** Marks the last proposal in the conversation as accepted or discarded. */
function settle(status) {
  const messages = chat.value.map((m, i, all) => (i === all.length - 1 && m.status === 'proposed' ? { ...m, status } : m))
  return messages
}

function accept() {
  const p = proposal.value
  layout.value = diagramRef.value?.positions() ?? layout.value
  // The ERLD, DDL and queries built from the previous model are generated again (App resets them on a new model).
  result.value = { ...result.value, model: p.model, diagram: p.diagram, chat: settle('accepted') }
  proposal.value = null
}

function discard() {
  proposal.value = null
  result.value = { ...result.value, chat: settle('discarded') }
}

async function generate() {
  loading.value = true
  error.value = ''
  try {
    result.value = await texterApi.extractConceptualModel(text.value, runs.value)
    proposal.value = null
    layout.value = null
    hovered.value = selected.value = null
  } catch (e) {
    error.value = e.message
  } finally {
    loading.value = false
  }
}

function edit() {
  result.value = null
  hovered.value = selected.value = null
}
</script>

<template>
  <main class="two-panels">
    <section class="panel">
      <div class="toolbar">
        <h2>Requirements</h2>
        <span class="spacer" />
        <template v-if="!isViewing">
          <button class="link" @click="text = LIBRARY_SAMPLE">Load example</button>
          <label class="runs" title="Run the extraction 3 times in parallel and keep what most runs found">
            <input type="checkbox" :checked="runs === 3" @change="setRuns($event.target.checked ? 3 : 1)" /> 3 runs (merge)
          </label>
          <button class="primary" :disabled="loading || text.trim().length < 10" @click="generate">
            {{ loading ? 'Generating…' : 'Generate diagram' }}
          </button>
        </template>
        <button v-else @click="edit">Edit text</button>
      </div>
      <RequirementsText
        v-model="text"
        :readonly="isViewing"
        :spans="active?.spans ?? []"
        :confidence-level="active?.confidenceLevel"
        :sentences="result?.sentences ?? []"
        :active-sentence-ids="active?.sentenceIds ?? []"
      />
      <details v-if="result?.notes.length" class="notes">
        <summary>Notes from the analysis ({{ result.notes.length }})</summary>
        <ul>
          <li v-for="(note, i) in result.notes" :key="i">{{ note }}</li>
        </ul>
      </details>
      <p v-if="error" class="error">{{ error }}</p>
      <ModelChat
        v-if="result"
        :messages="chat"
        :proposal="proposal"
        :busy="thinking"
        :error="chatError"
        @send="send"
        @accept="accept"
        @discard="discard"
      />
    </section>

    <section class="panel">
      <div class="toolbar">
        <h2 title="Hover over or click an element to see the facts and sentences it comes from">PMER diagram</h2>
        <span class="spacer" />
        <ConfidenceLegend v-if="result" :nodes="shown.nodes" />
        <button v-if="result" @click="diagramRef?.relayout()">Re-layout</button>
      </div>
      <div class="diagram-host">
        <ErDiagram ref="diagramRef" :model="shown" :positions="layout ?? props.positions" @hover="hovered = $event" @select="selected = $event" />
        <div v-if="loading" class="overlay">The LLM is analysing the text{{ runs > 1 ? ` (${runs} runs in parallel)` : '' }}…</div>
        <div v-else-if="!result" class="overlay muted">Enter requirements and generate the diagram.</div>
        <!-- Over the diagram, so hovering does not resize it. -->
        <ElementDetails v-if="result && active" class="details-overlay" :element="active" :facts="result.model.facts" :chat="chat" />
      </div>
    </section>
  </main>
</template>

<style scoped>
.runs {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  font-size: 13px;
  color: var(--muted);
}
.diagram-host {
  position: relative;
  flex: 1;
  min-height: 220px;
  border: 1px solid var(--border);
  border-radius: 8px;
  overflow: hidden;
}
.overlay {
  position: absolute;
  inset: 0;
  display: grid;
  place-items: center;
  background: rgba(251, 251, 252, 0.85);
  font-size: 15px;
}
.overlay.muted {
  color: var(--muted);
}
.notes {
  font-size: 13px;
  color: var(--muted);
}
.notes summary {
  cursor: pointer;
}
.notes ul {
  margin: 6px 0 0;
  padding-left: 18px;
}
</style>
