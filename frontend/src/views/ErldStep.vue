<script setup>
import { computed, nextTick, onMounted, ref } from 'vue'
import RequirementsText from '../components/RequirementsText.vue'
import ErldEditor from '../components/ErldEditor.vue'
import ErDiagram from '../components/ErDiagram.vue'
import ConfidenceLegend from '../components/ConfidenceLegend.vue'
import ElementDetails from '../components/ElementDetails.vue'
import { attributionAt } from '../diagram/lineAttribution'
import { texterApi } from '../services/texterApi'

const props = defineProps({
  text: { type: String, required: true },
  /** Result of step 1: { model, sentences, ... } */
  conceptual: { type: Object, required: true },
  /** Layout of the step 1 diagram { key: [x, y] }: the ERLD diagram starts from it */
  layout: { type: Function, default: () => null }
})
/** { code, errors, view: { code, model, diagram } – the diagram drawn from this code } */
const erld = defineModel('erld', { type: Object, default: null })
/** The requirements got new sentences: { text, sentences } */
const emit = defineEmits(['text-extended'])

const modelName = ref('Texter')
const includeAttribution = ref(true)
const loading = ref(false)
const error = ref('')
const currentLine = ref(0)
const editor = ref(null)
const validated = ref(false)

// Left panel: the requirements, or the diagram drawn from the (edited) ERLD.
const left = ref('text')
const drawing = ref(false)
const drawErrors = ref([])
const hovered = ref(null)
const selected = ref(null)
const seed = ref(null)
const view = computed(() => erld.value?.view ?? null)
const stale = computed(() => !!view.value && view.value.code !== erld.value?.code)
const edited = computed(() => (view.value?.diagram.nodes ?? []).filter((n) => n.confidenceLevel === 'Edited').length)

async function draw() {
  if (!erld.value) return
  drawing.value = true
  drawErrors.value = []
  error.value = ''
  try {
    const code = erld.value.code
    const result = await texterApi.erldDiagram(code, props.conceptual.model, props.conceptual.sentences)
    if (result.errors.length) {
      drawErrors.value = result.errors
      return
    }
    seed.value = props.layout()
    erld.value = { ...erld.value, view: { code, model: result.model, diagram: result.diagram } }
    hovered.value = selected.value = null
  } catch (e) {
    error.value = e.message
  } finally {
    drawing.value = false
  }
}

// The text follows the model: one template sentence per element added or changed in ERLD.
const describing = ref(false)
const added = ref(null) // [{ id, text, elements }]

async function describe() {
  describing.value = true
  error.value = ''
  try {
    const result = await texterApi.verbalizeErld(erld.value.code, props.conceptual.model, props.conceptual.sentences, props.text)
    added.value = result.added
    if (result.added.length === 0) return
    emit('text-extended', { text: result.text, sentences: result.sentences })
    erld.value = { ...erld.value, code: result.code, errors: [] }
    validated.value = true
    await nextTick()
    await draw()
  } catch (e) {
    error.value = e.message
  } finally {
    describing.value = false
  }
}

function showDiagram() {
  left.value = 'diagram'
  if (!view.value || stale.value) draw()
}

onMounted(() => {
  if (!erld.value) generate()
})

async function generate() {
  loading.value = true
  error.value = ''
  try {
    erld.value = await texterApi.generateErld(props.conceptual.model, modelName.value, includeAttribution.value)
    validated.value = true
  } catch (e) {
    error.value = e.message
  } finally {
    loading.value = false
  }
}

async function validate() {
  try {
    // Keeps the diagram drawn from the ERLD (it shows as stale once the code changed).
    erld.value = { ...erld.value, ...(await texterApi.validateErld(erld.value.code)) }
    validated.value = true
  } catch (e) {
    error.value = e.message
  }
}

function onEdit(code) {
  erld.value = { ...erld.value, code }
  validated.value = false
}

/** @source / @confidence of the current line (or of the annotation above a declaration). */
const attribution = computed(() => attributionAt(erld.value?.code, currentLine.value, props.conceptual.sentences))
</script>

<template>
  <main class="two-panels">
    <section v-if="left === 'diagram'" class="panel">
      <div class="toolbar">
        <div class="tabs">
          <button @click="left = 'text'">Requirements</button>
          <button class="current">Diagram (ERLD)</button>
        </div>
        <span class="spacer" />
        <ConfidenceLegend v-if="view" compact :nodes="view.diagram.nodes" />
        <button :disabled="drawing" :class="{ primary: stale }" :title="stale ? 'The ERLD changed since the diagram was drawn' : 'Draw the diagram again from the ERLD'" @click="draw">
          {{ drawing ? 'Drawing…' : 'Redraw' }}
        </button>
      </div>
      <div class="diagram-host">
        <ErDiagram v-if="view" :model="view.diagram" :positions="seed" @hover="hovered = $event" @select="selected = $event" />
        <div v-if="drawing" class="overlay">Drawing the diagram from the ERLD…</div>
        <div v-else-if="drawErrors.length" class="overlay muted">The ERLD has errors – fix them to draw the diagram.</div>
        <ElementDetails v-if="view && (hovered ?? selected)" class="details-overlay" :element="hovered ?? selected" :facts="view.model.facts" />
      </div>
      <ul v-if="drawErrors.length" class="errors">
        <li v-for="(e, i) in drawErrors" :key="i" @click="editor?.goToLine(e.line)"><b>{{ e.line }}:{{ e.column }}</b> {{ e.message }}</li>
      </ul>
      <div v-else-if="view" class="hint describe">
        <span>
          <b v-if="stale" class="stale">The ERLD changed since this diagram was drawn – Redraw. </b>
          Drawn from the ERLD.
          <template v-if="edited">Blue: {{ edited }} element(s) added or changed in ERLD;</template>
          the rest keeps its attribution to the text.
        </span>
        <button v-if="edited && !stale" :disabled="describing" title="Append a sentence for each blue element to the requirements and link the element to it" @click="describe">
          {{ describing ? 'Adding…' : 'Add to requirements' }}
        </button>
      </div>
      <div v-if="added" class="added">
        <template v-if="added.length">
          Added to the requirements:
          <ul><li v-for="s in added" :key="s.id"><b>{{ s.id }}</b> {{ s.text }}</li></ul>
        </template>
        <template v-else>Every change is already described in the requirements.</template>
      </div>

    </section>

    <section v-else class="panel">
      <div class="toolbar">
        <div class="tabs">
          <button class="current">Requirements</button>
          <button title="The diagram drawn from the (edited) ERLD" @click="showDiagram">Diagram (ERLD)</button>
        </div>
      </div>
      <RequirementsText
        :model-value="text"
        readonly
        :spans="attribution.spans"
        :confidence-level="attribution.level"
        :sentences="conceptual.sentences"
        :active-sentence-ids="attribution.sentenceIds"
      />
      <p class="hint">Hover over or move the cursor to an ERLD line with <code>@source</code> to see the text it comes from.</p>
    </section>

    <section class="panel">
      <div class="toolbar">
        <h2>ERLD</h2>
        <input v-model="modelName" class="model-name" title="Model name" />
        <label class="check"><input v-model="includeAttribution" type="checkbox" /> attribution</label>
        <span class="spacer" />
        <button :disabled="loading" @click="generate">{{ loading ? 'Generating…' : 'Regenerate' }}</button>
        <button class="primary" :disabled="!erld" @click="validate">Validate</button>
      </div>
      <div class="editor-host">
        <ErldEditor
          v-if="erld"
          ref="editor"
          :model-value="erld.code"
          :errors="erld.errors"
          @update:model-value="onEdit"
          @line="currentLine = $event"
        />
      </div>
      <div v-if="erld" class="status">
        <template v-if="!validated"><span class="muted">Changed – validate to check the syntax.</span></template>
        <template v-else-if="erld.errors.length === 0"><span class="ok">✓ Valid ERLD</span></template>
        <ul v-else class="errors">
          <li v-for="(e, i) in erld.errors" :key="i" @click="editor?.goToLine(e.line)">
            <b>{{ e.line }}:{{ e.column }}</b> {{ e.message }}
          </li>
        </ul>
      </div>
      <p v-if="error" class="error">{{ error }}</p>
    </section>
  </main>
</template>

<style scoped>
.stale {
  color: #8f5f00;
}
.describe {
  display: flex;
  align-items: center;
  gap: 10px;
  justify-content: space-between;
}
.added {
  font-size: 13px;
  color: #1d4a94;
  background: #e5effd;
  border: 1px solid #2f6fd6;
  border-radius: 6px;
  padding: 6px 10px;
  max-height: 120px;
  overflow: auto;
}
.added ul {
  margin: 4px 0 0;
  padding-left: 18px;
}
.tabs {
  display: flex;
  gap: 4px;
}
.tabs button.current {
  background: var(--accent);
  border-color: var(--accent);
  color: white;
}
.spacer {
  flex: 1;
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
.editor-host {
  flex: 1;
  min-height: 0;
}
.model-name {
  width: 140px;
  padding: 5px 8px;
  border: 1px solid var(--border);
  border-radius: 6px;
  font: inherit;
  font-size: 14px;
}
.check {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  font-size: 13px;
  color: var(--muted);
}
.status {
  font-size: 13px;
  min-height: 20px;
}
.ok {
  color: #1e6b2e;
  font-weight: 600;
}
.muted,
.hint {
  color: var(--muted);
}
.hint {
  margin: 0;
  font-size: 13px;
}
.errors {
  margin: 0;
  padding-left: 18px;
  color: #b02a2a;
  max-height: 90px;
  overflow: auto;
}
.errors li {
  cursor: pointer;
}
</style>
