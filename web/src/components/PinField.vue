<script setup lang="ts">
import { useId } from 'vue'

// 4 位數 PIN 輸入：只收數字、字元遮蔽；有自製鍵盤時不喚起系統鍵盤。
const props = defineProps<{ label: string; hint?: string; autocomplete?: string; inputId?: string; virtualKeypad?: boolean }>()
const model = defineModel<string>({ required: true })
const generated = useId()
const id = props.inputId ?? generated

function onInput(event: Event) {
  const el = event.target as HTMLInputElement
  const digits = el.value.replace(/\D/g, '').slice(0, 4)
  if (el.value !== digits) el.value = digits
  model.value = digits
}
</script>

<template>
  <div class="field">
    <slot name="label" :id="id" :label="label"><label :for="id">{{ label }}</label></slot>
    <input
      :id="id"
      class="input pin"
      type="password"
      :inputmode="virtualKeypad ? 'none' : 'numeric'"
      pattern="[0-9]{4}"
      maxlength="4"
      :autocomplete="autocomplete ?? 'off'"
      :value="model"
      :aria-describedby="hint ? `${id}-hint` : undefined"
      @input="onInput"
    />
    <p v-if="hint" :id="`${id}-hint`" class="hint">{{ hint }}</p>
  </div>
</template>
