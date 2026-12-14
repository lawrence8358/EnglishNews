<script setup lang="ts">
import { useId } from 'vue'

// 管理員的帳號密碼欄位：字元以圓點遮住，標籤與提示都跟輸入框綁定
const props = defineProps<{ label: string; hint?: string; autocomplete: 'current-password' | 'new-password'; inputId?: string }>()
const model = defineModel<string>({ required: true })
const generated = useId()
const id = props.inputId ?? generated
</script>

<template>
  <div class="field">
    <label :for="id">{{ label }}</label>
    <input
      :id="id"
      v-model="model"
      class="input wide"
      type="password"
      maxlength="128"
      :autocomplete="autocomplete"
      :aria-describedby="hint ? `${id}-hint` : undefined"
    />
    <p v-if="hint" :id="`${id}-hint`" class="hint">{{ hint }}</p>
  </div>
</template>
