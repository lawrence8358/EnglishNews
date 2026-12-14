const pad = (value: number) => String(value).padStart(2, '0')

const clock = (date: Date) => `${pad(date.getHours())}:${pad(date.getMinutes())}`

const startOfDay = (date: Date) => new Date(date.getFullYear(), date.getMonth(), date.getDate())

/** 側邊欄與下次同步用：今天／明天／昨天 HH:mm，其他日期 MM/DD HH:mm。 */
export function formatWhen(iso: string, now = new Date()): string {
  const date = new Date(iso)
  const dayDiff = Math.round((startOfDay(date).getTime() - startOfDay(now).getTime()) / 86_400_000)
  if (dayDiff === 0) return `今天 ${clock(date)}`
  if (dayDiff === 1) return `明天 ${clock(date)}`
  if (dayDiff === -1) return `昨天 ${clock(date)}`
  const sameYear = date.getFullYear() === now.getFullYear()
  return `${sameYear ? '' : `${date.getFullYear()}/`}${pad(date.getMonth() + 1)}/${pad(date.getDate())} ${clock(date)}`
}

/** 同步紀錄表用：一律 MM/DD HH:mm（跨年才加年份）。 */
export function formatDateTime(iso: string, now = new Date()): string {
  const date = new Date(iso)
  const sameYear = date.getFullYear() === now.getFullYear()
  return `${sameYear ? '' : `${date.getFullYear()}/`}${pad(date.getMonth() + 1)}/${pad(date.getDate())} ${clock(date)}`
}

const weekdays = ['日', '一', '二', '三', '四', '五', '六']

/** 單字卡下次複習的日子：明天（12月14日，週一）、3 天後（12月16日，週三）；今天或更早都說「今天」。 */
export function formatDueDay(iso: string, now = new Date()): string {
  const date = new Date(iso)
  const dayDiff = Math.round((startOfDay(date).getTime() - startOfDay(now).getTime()) / 86_400_000)
  if (dayDiff <= 0) return '今天'
  const day = `${date.getMonth() + 1}月${date.getDate()}日，週${weekdays[date.getDay()]}`
  return `${dayDiff === 1 ? '明天' : `${dayDiff} 天後`}（${day}）`
}
