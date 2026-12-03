<script setup>
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'
import go from 'gojs'
import { DerLayout, linkTemplates, nodeTemplates } from '../diagram/templates'

const props = defineProps({
  /** GoJS model data { nodes, links } from the backend */
  model: { type: Object, default: null },
  /** Saved node locations { key: [x, y] }: applied instead of the automatic layout when the model is loaded */
  positions: { type: Object, default: null }
})
const emit = defineEmits(['hover', 'select'])

const container = ref(null)
let diagram = null
let pending = null

onMounted(() => {
  diagram = new go.Diagram(container.value, {
    layout: new DerLayout(),
    initialAutoScale: go.AutoScale.Uniform,
    padding: 30,
    'undoManager.isEnabled': true,
    // The diagram shows the model: elements are changed in the text or the ERLD, here they are only moved.
    allowDelete: false,
    allowCopy: false,
    allowInsert: false,
    allowTextEdit: false,
    'animationManager.isEnabled': false,
    nodeTemplateMap: nodeTemplates({ onHover: (data) => emit('hover', data) }),
    linkTemplateMap: linkTemplates({ onHover: (data) => emit('hover', data) })
  })

  // A saved layout replaces the automatic one. Nodes without a saved location (e.g. added in ERLD) keep their
  // place relative to each other, moved next to the saved part: beside a placed neighbour, else right of it all.
  diagram.addDiagramListener('InitialLayoutCompleted', () => {
    if (!pending) return
    const saved = pending
    pending = null
    diagram.commit(() => {
      const placed = new go.Set()
      const unplaced = []
      diagram.nodes.each((n) => {
        const p = saved[n.key]
        if (Array.isArray(p)) {
          n.location = new go.Point(p[0], p[1])
          placed.add(n)
        } else unplaced.push(n)
      })
      if (unplaced.length === 0 || placed.count === 0) return

      const savedBounds = diagram.computePartsBounds(placed)
      const group = new go.Set(unplaced)
      const groupBounds = diagram.computePartsBounds(group)
      // Anchor: an unplaced node linked to a placed one goes beside that one; otherwise the group goes to the right.
      let anchor = null
      for (const n of unplaced) {
        const neighbour = n.findNodesConnected().filter((m) => placed.has(m)).first()
        if (neighbour) {
          anchor = { node: n, at: new go.Point(neighbour.actualBounds.right + 80, neighbour.actualBounds.y) }
          break
        }
      }
      const dx = anchor ? anchor.at.x - anchor.node.actualBounds.x : savedBounds.right + 120 - groupBounds.x
      const dy = anchor ? anchor.at.y - anchor.node.actualBounds.y : savedBounds.y - groupBounds.y
      diagram.moveParts(group, new go.Point(dx, dy), false)
    }, null)
    diagram.zoomToFit()
  })

  diagram.addDiagramListener('ChangedSelection', () => {
    emit('select', diagram.selection.first()?.data ?? null)
  })

  load(props.model)

  // The panel changes size (chat below it, window resized): fit the diagram again.
  let timer = null
  resizeObserver = new ResizeObserver(() => {
    clearTimeout(timer)
    timer = setTimeout(() => {
      if (!diagram) return
      diagram.requestUpdate()
      diagram.zoomToFit()
    }, 150)
  })
  resizeObserver.observe(container.value)
})

let resizeObserver = null

onBeforeUnmount(() => {
  resizeObserver?.disconnect()
  if (diagram) diagram.div = null
})

watch(() => props.model, load)

function load(model) {
  if (!diagram) return
  // GoJS mutates its data (e.g. __gohashid), so it gets its own copy, not Vue's reactive objects.
  const copy = JSON.parse(JSON.stringify(model ?? { nodes: [], links: [] }))
  pending = model && props.positions ? props.positions : null
  diagram.model = new go.GraphLinksModel(copy.nodes, copy.links)
}

/** Re-runs the layout (e.g. after the user moved nodes around). */
function relayout() {
  diagram?.layoutDiagram(true)
  diagram?.zoomToFit()
}

/** Current node locations { key: [x, y] }, to save the layout with the project. */
function positions() {
  const result = {}
  diagram?.nodes.each((n) => {
    if (n.location.isReal()) result[n.key] = [Math.round(n.location.x * 10) / 10, Math.round(n.location.y * 10) / 10]
  })
  return result
}

defineExpose({ relayout, positions })
</script>

<template>
  <div ref="container" class="er-diagram" />
</template>

<style scoped>
.er-diagram {
  width: 100%;
  height: 100%;
  background: #fbfbfc;
}
</style>
