<script setup>
import { onMounted, ref } from 'vue'
import { texterApi } from '../services/texterApi'

const props = defineProps({
  /** 'save' or 'open' */
  mode: { type: String, required: true },
  /** The open project { id, name, number }, or null */
  current: { type: Object, default: null },
  /** Returns the state to save */
  getState: { type: Function, required: true }
})
const emit = defineEmits(['close', 'opened', 'saved'])

const projects = ref([])
const expanded = ref(null) // { id, versions }
const loading = ref(false)
const busy = ref(false)
const error = ref('')

const comment = ref('')
const newName = ref('')
const asNew = ref(!props.current)
const renaming = ref(null) // { id, name }

onMounted(() => {
  if (props.mode === 'open') load()
})

async function load() {
  loading.value = true
  error.value = ''
  try {
    projects.value = await texterApi.listProjects()
  } catch (e) {
    error.value = e.message
  } finally {
    loading.value = false
  }
}

async function toggle(project) {
  if (expanded.value?.id === project.id) {
    expanded.value = null
    return
  }
  try {
    const details = await texterApi.getProject(project.id)
    expanded.value = { id: project.id, versions: details.versions }
  } catch (e) {
    error.value = e.message
  }
}

async function open(id, version) {
  busy.value = true
  error.value = ''
  try {
    emit('opened', await texterApi.openProject(id, version))
  } catch (e) {
    error.value = e.message
  } finally {
    busy.value = false
  }
}

async function save() {
  busy.value = true
  error.value = ''
  try {
    const state = props.getState()
    const saved = asNew.value
      ? await texterApi.createProject(newName.value.trim(), state, comment.value.trim())
      : await texterApi.saveProject(props.current.id, state, comment.value.trim())
    emit('saved', saved)
  } catch (e) {
    error.value = e.message
  } finally {
    busy.value = false
  }
}

async function rename() {
  const { id, name } = renaming.value
  try {
    await texterApi.renameProject(id, name)
    renaming.value = null
    await load()
  } catch (e) {
    error.value = e.message
  }
}

async function remove(project) {
  if (!window.confirm(`Delete project "${project.name}" with all its ${project.versions} version(s)? This cannot be undone.`)) return
  try {
    await texterApi.deleteProject(project.id)
    if (expanded.value?.id === project.id) expanded.value = null
    await load()
  } catch (e) {
    error.value = e.message
  }
}

const when = (iso) => new Date(iso).toLocaleString('sr-Latn-RS', { dateStyle: 'medium', timeStyle: 'short' })
</script>

<template>
  <div class="backdrop" @click.self="emit('close')">
    <div class="dialog" role="dialog" aria-modal="true">
      <header>
        <h2>{{ mode === 'save' ? 'Save project' : 'Open project' }}</h2>
        <button class="link" @click="emit('close')">Close</button>
      </header>

      <!-- Save -->
      <form v-if="mode === 'save'" class="save" @submit.prevent="save">
        <template v-if="current">
          <label class="radio"><input v-model="asNew" type="radio" :value="false" /> New version of <b>{{ current.name }}</b> (v{{ current.number + 1 }})</label>
          <label class="radio"><input v-model="asNew" type="radio" :value="true" /> New project</label>
        </template>
        <label v-if="asNew">
          Name
          <input v-model="newName" maxlength="200" placeholder="e.g. Biblioteka – studija A" autofocus />
        </label>
        <label>
          Comment <span class="muted">(optional)</span>
          <input v-model="comment" maxlength="500" placeholder="what changed in this version" />
        </label>
        <div class="actions">
          <button type="button" @click="emit('close')">Cancel</button>
          <button class="primary" type="submit" :disabled="busy || (asNew && !newName.trim())">{{ busy ? 'Saving…' : 'Save' }}</button>
        </div>
      </form>

      <!-- Open -->
      <div v-else class="list">
        <p v-if="loading" class="muted">Loading…</p>
        <p v-else-if="projects.length === 0 && !error" class="muted">No saved projects yet.</p>
        <ul>
          <li v-for="p in projects" :key="p.id" :class="{ current: p.id === current?.id }">
            <div class="row">
              <template v-if="renaming?.id === p.id">
                <input v-model="renaming.name" class="rename" maxlength="200" @keydown.enter="rename" @keydown.esc="renaming = null" />
                <button @click="rename">OK</button>
              </template>
              <template v-else>
                <button class="name link" :title="'Versions of ' + p.name" @click="toggle(p)">{{ expanded?.id === p.id ? '▾' : '▸' }} {{ p.name }}</button>
                <span class="muted small">v{{ p.versions }} · {{ when(p.updatedAt) }}</span>
                <span class="spacer" />
                <button class="primary" :disabled="busy" @click="open(p.id)">Open</button>
                <button class="link small" @click="renaming = { id: p.id, name: p.name }">Rename</button>
                <button class="link small danger" @click="remove(p)">Delete</button>
              </template>
            </div>
            <ol v-if="expanded?.id === p.id" class="versions">
              <li v-for="v in expanded.versions" :key="v.number">
                <button class="link" :disabled="busy" @click="open(p.id, v.number)">v{{ v.number }}</button>
                <span class="muted small">{{ when(v.savedAt) }}</span>
                <span v-if="v.comment" class="small">– {{ v.comment }}</span>
              </li>
            </ol>
          </li>
        </ul>
      </div>

      <p v-if="error" class="error">{{ error }}</p>
    </div>
  </div>
</template>

<style scoped>
.backdrop {
  position: fixed;
  inset: 0;
  z-index: 50;
  display: grid;
  place-items: center;
  background: rgba(20, 24, 31, 0.35);
}
.dialog {
  width: min(640px, calc(100vw - 32px));
  max-height: calc(100vh - 64px);
  overflow: auto;
  background: white;
  border-radius: 10px;
  padding: 16px 20px;
  box-shadow: 0 12px 40px rgba(0, 0, 0, 0.2);
}
header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
h2 {
  margin: 0 0 8px;
  font-size: 17px;
}
.save {
  display: flex;
  flex-direction: column;
  gap: 12px;
}
.save label {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 14px;
}
.save label.radio {
  flex-direction: row;
  align-items: center;
  gap: 6px;
}
.save input:not([type='radio']),
.rename {
  padding: 6px 8px;
  border: 1px solid var(--border);
  border-radius: 6px;
  font: inherit;
  font-size: 14px;
}
.actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}
.list ul {
  list-style: none;
  margin: 0;
  padding: 0;
}
.list > ul > li {
  border-bottom: 1px solid var(--border);
  padding: 8px 0;
}
.list > ul > li.current .name {
  font-weight: 700;
}
.row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.name {
  font-size: 15px;
  text-align: left;
}
.versions {
  margin: 6px 0 0 20px;
  padding: 0;
  list-style: none;
  display: flex;
  flex-direction: column;
  gap: 4px;
}
.versions li {
  display: flex;
  gap: 8px;
  align-items: baseline;
}
.small {
  font-size: 12px;
}
.muted {
  color: var(--muted);
}
.danger {
  color: #b02a2a;
}
.spacer {
  flex: 1;
}
</style>
