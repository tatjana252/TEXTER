<script setup>
import { nextTick, ref, watch } from 'vue'

const props = defineProps({
  /** [{ role: 'user' | 'assistant', id?, text, status?: 'proposed' | 'accepted' | 'discarded', changes?, errors? }] */
  messages: { type: Array, default: () => [] },
  /** The pending proposal { messageId, changes, errors }, or null */
  proposal: { type: Object, default: null },
  busy: { type: Boolean, default: false },
  error: { type: String, default: '' }
})
const emit = defineEmits(['send', 'accept', 'discard'])

const draft = ref('')
const list = ref(null)

function send() {
  const text = draft.value.trim()
  if (!text || props.busy || props.proposal) return
  emit('send', text)
  draft.value = ''
}

watch(
  () => [props.messages.length, props.busy],
  async () => {
    await nextTick()
    if (list.value) list.value.scrollTop = list.value.scrollHeight
  }
)

const KIND = { added: '+', changed: '~', removed: '−' }
</script>

<template>
  <div class="chat">
    <div ref="list" class="messages">
      <p v-if="messages.length === 0" class="muted">
        Tell the model what to change, e.g. “Struktura is not a weak entity” or “add a publisher who publishes books”.
        You see the proposal on the diagram and accept or discard it.
        Or ask why, e.g. “why is Copy a weak entity?” – select an element first and ask “why is this so?”.
      </p>
      <div v-for="(m, i) in messages" :key="i" class="message" :class="m.role">
        <span v-if="m.id" class="id">{{ m.id }}</span>
        <span class="text">{{ m.text }}</span>
        <ul v-if="m.changes?.length" class="changes">
          <li v-for="(c, j) in m.changes" :key="j" :class="c.kind"><b>{{ KIND[c.kind] }}</b> {{ c.element }}</li>
        </ul>
        <ul v-if="m.errors?.length" class="changes skipped">
          <li v-for="(e, j) in m.errors" :key="j">skipped: {{ e }}</li>
        </ul>
        <span v-if="m.status && m.status !== 'proposed'" class="status" :class="m.status">{{ m.status }}</span>
      </div>
      <div v-if="busy" class="message assistant muted">Thinking…</div>
    </div>

    <div v-if="proposal" class="proposal">
      <span>Proposal shown on the diagram (blue): {{ proposal.changes.length }} change(s).</span>
      <span class="spacer" />
      <button @click="emit('discard')">Discard</button>
      <button class="primary" @click="emit('accept')">Accept</button>
    </div>
    <form v-else class="input" @submit.prevent="send">
      <input v-model="draft" :disabled="busy" maxlength="4000" placeholder="What should change, or why is something so?" />
      <button class="primary" type="submit" :disabled="busy || !draft.trim()">Send</button>
    </form>
    <p v-if="error" class="error">{{ error }}</p>
  </div>
</template>

<style scoped>
.chat {
  display: flex;
  flex-direction: column;
  gap: 6px;
  flex-shrink: 0;
  border-top: 1px solid var(--border);
  padding-top: 8px;
}
.messages {
  /* Below the requirements text, which takes the rest of the panel. */
  flex-shrink: 0;
  min-height: 120px;
  max-height: 220px;
  overflow: auto;
  display: flex;
  flex-direction: column;
  gap: 6px;
  font-size: 13px;
}
.message {
  padding: 6px 10px;
  border-radius: 8px;
  max-width: 92%;
}
.message .text {
  white-space: pre-wrap;
}
.message.user {
  align-self: flex-end;
  background: #e5effd;
}
.message.assistant {
  align-self: flex-start;
  background: white;
  border: 1px solid var(--border);
}
.id {
  font-weight: 700;
  margin-right: 6px;
  color: #1d4a94;
}
.changes {
  margin: 4px 0 0;
  padding-left: 16px;
  list-style: none;
}
.changes .added b {
  color: #1e6b2e;
}
.changes .removed b {
  color: #b02a2a;
}
.changes .changed b {
  color: #1d4a94;
}
.changes.skipped {
  color: #8f5f00;
}
.status {
  display: inline-block;
  margin-left: 8px;
  font-size: 11px;
  padding: 0 6px;
  border-radius: 8px;
  border: 1px solid var(--border);
  color: var(--muted);
}
.status.accepted {
  border-color: #2f9e44;
  color: #1e6b2e;
}
.proposal {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 6px 10px;
  border: 1px solid #2f6fd6;
  background: #e5effd;
  border-radius: 8px;
  font-size: 13px;
}
.input {
  display: flex;
  gap: 8px;
}
.input input {
  flex: 1;
  min-width: 0;
  padding: 6px 10px;
  border: 1px solid var(--border);
  border-radius: 6px;
  font: inherit;
  font-size: 14px;
}
.muted {
  color: var(--muted);
}
.spacer {
  flex: 1;
}
</style>
