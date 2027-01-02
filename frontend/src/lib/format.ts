import type { Batch, GroupKind, ImportMode, MediaKind, Replica, Verdict } from './api/contracts'
import { ApiError } from './api/client'

const decimal = new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 1 })
const calendar = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' })
const operational = new Intl.DateTimeFormat('ru-RU', { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })

export const number = (value: number) => decimal.format(value)
export const batchActive = (batch: Batch) => batch.state === 'Queued' || batch.state === 'Running'
export const modeName: Record<ImportMode, string> = { Copy: 'Копирование', Move: 'Перенос', Index: 'Индексация' }
export const kindName: Record<MediaKind, string> = { Jpeg: 'JPEG', Raw: 'RAW', Xmp: 'XMP', Video: 'MP4', Heif: 'HEIF' }
export const actionName = { New: 'Новый', Duplicate: 'Повтор', Rename: 'Новое имя', Skip: 'Пропуск' }
export const batchName: Record<Batch['state'], string> = {
  Queued: 'В очереди', Running: 'Импорт', Completed: 'Готово', Failed: 'Ошибка'
}
export const verdictName: Record<Verdict, string> = {
  Highlight: 'Лучшее', Pick: 'Отобрано', Review: 'На проверку', Alternative: 'Альтернатива', Reject: 'Отклонено'
}
export const verdicts = Object.keys(verdictName) as Verdict[]
export const groupName: Record<GroupKind, string> = {
  Burst: 'Серия', Bracket: 'Брекетинг', Uncertain: 'Возможная серия'
}
export const replicaName: Record<Replica, string> = {
  None: 'Без копии', Pending: 'Копирование', Verified: 'Копия проверена',
  Offline: 'Носитель отключён', Missing: 'Копия отсутствует', Damaged: 'Копия повреждена'
}

export function plural(count: number, one: string, few: string, many: string) {
  const ending = count % 10
  if (count % 100 >= 11 && count % 100 <= 14) return many
  return ending === 1 ? one : ending >= 2 && ending <= 4 ? few : many
}

export const shots = (count: number) => `${number(count)} ${plural(count, 'кадр', 'кадра', 'кадров')}`
export const files = (count: number) => `${number(count)} ${plural(count, 'файл', 'файла', 'файлов')}`
export const percent = (part: number, total: number) => total ? Math.round(part / total * 100) : 0

export function bytes(size: number) {
  const units = ['Б', 'КиБ', 'МиБ', 'ГиБ', 'ТиБ']
  let index = 0
  while (size >= 1024 && index < units.length - 1) {
    size /= 1024
    index++
  }
  return `${number(size)} ${units[index]}`
}

export function dayLabel(captured: string | null) {
  if (!captured) return 'Без даты'
  // Only the recorded wall-clock day belongs to the archive, independent of the viewing timezone.
  const day = Date.parse(captured.slice(0, 10) + 'T00:00:00Z')
  return Number.isFinite(day) ? calendar.format(day).replace(/ г\.$/, '') : 'Без даты'
}

export function capturedAt(captured: string | null, offset: string | null) {
  if (!captured) return 'Без даты'
  const time = captured.slice(11, 19)
  return [dayLabel(captured), time, offset && `UTC${offset}`].filter(Boolean).join(' · ')
}

export function timestamp(iso: string | null) {
  const ms = iso && Date.parse(iso)
  return typeof ms === 'number' && Number.isFinite(ms) ? operational.format(ms) : '—'
}

export function shutter(seconds: number) {
  return seconds < 1 && seconds > 0 ? `1/${Math.round(1 / seconds)} с` : `${number(seconds)} с`
}

export function duration(seconds: number) {
  const s = Math.floor(seconds)
  const hours = Math.floor(s / 3600)
  return [hours || null, hours ? String(Math.floor(s / 60) % 60).padStart(2, '0') : Math.floor(s / 60), String(s % 60).padStart(2, '0')]
    .filter(part => part !== null).join(':')
}

const labels: Record<string, string> = {
  temporary: 'Временный файл', empty: 'Пустой файл', unsupported: 'Неподдерживаемый формат',
  cameraThumbnail: 'Миниатюра видео с камеры',
  unstable: 'Загрузка ещё не завершена', linked: 'Ссылка на другой путь', inaccessible: 'Нет доступа',
  invalidMedia: 'Файл не читается', undated: 'Нет даты съёмки', changed: 'Источник изменился',
  offline: 'Источник отключён', conflict: 'Имя занято', damaged: 'Повреждение файла',
  missing: 'Файл не найден', backupOffline: 'Резервный диск отключён',
  previewUnavailable: 'Нет превью', codecUnsupported: 'Кодек не поддерживается',
  restorePaused: 'Задание остановлено при восстановлении каталога.',
  error: 'Ошибка обработки', sharpest: 'Самый резкий кадр в серии', clipped: 'Потеря деталей в светах или тенях',
  soft: 'Низкая резкость', close: 'Оценки близки', bracket: 'Защищённая серия брекетинга',
  uncertain: 'Неоднозначная серия', best: 'Лучшая оценка в серии', alternate: 'Альтернатива основному кадру',
  needsReview: 'Нужна проверка', missingPreview: 'Нет превью для анализа', wellExposed: 'Ровная экспозиция',
  Exif: 'EXIF', ExifTool: 'ExifTool', Companion: 'Парный файл', QuickTime: 'QuickTime',
  planExpired: 'План устарел. Проверьте папку ещё раз.',
  originDenied: 'Откройте приложение с локального адреса.',
  csrf: 'Обновите страницу для подтверждения сеанса.',
  storageError: 'Не удалось сохранить данные. Проверьте место и доступ к диску.',
  archiveOffline: 'Папка архива недоступна. Проверьте подключение носителя.',
  objectStoreOffline: 'Хранилище S3 недоступно. Проверьте подключение и бакет.',
  objectStoreDenied: 'Нет доступа к S3. Проверьте ключи и права на бакет.',
  objectStoreChanged: 'Изменилось хранилище S3. Верните прежние настройки для этой партии.',
  catalogueUnavailable: 'Каталог недоступен. Проверьте журнал запуска сервера.',
  toolUnavailable: 'На сервере нет необходимой утилиты для работы с медиа.',
  metadataUnavailable: 'Не удалось прочитать метаданные.',
  mediaTimeout: 'Файл обрабатывался слишком долго.',
  mediaLimit: 'Изображение превышает допустимый размер.',
  groupMissing: 'Состав серии изменился. Откройте кадр заново.',
  backupMissing: 'Резервная папка не настроена.',
  invalidSelection: 'Проверьте состав подборки.',
  invalidName: 'Укажите непустое название длиной до 120 символов.',
  invalidShare: 'Для защиты альбома нужен пароль от 8 до 512 символов.',
  modeDenied: 'Этот режим запрещён для источника.',
  tooManyFiles: 'Выберите папку с количеством файлов до 25 000.',
  nothingToUndo: 'Все изменения отменены.',
  invalidAsset: 'Версия не принадлежит снимку или подтверждённому варианту.',
  invalidChoice: 'Проверьте оценку и метки.',
  notFailed: 'Обработка уже возобновлена.',
  requestConflict: 'Запрос относится к другому плану. Начните новый импорт.',
  versionConflict: 'Данные изменились. Обновите просмотр и повторите действие.'
}

export function label(code: string | null, fallback = 'Требуется проверка') {
  return code && Object.hasOwn(labels, code) ? labels[code] : fallback
}

export function failure(error: unknown) {
  if (error instanceof ApiError) {
    if (error.code && Object.hasOwn(labels, error.code)) return labels[error.code]
    switch (error.status) {
      case 400: return 'Проверьте параметры запроса.'
      case 401: return 'Сеанс завершён. Войдите снова.'
      case 403: return 'Доступ запрещён. Обновите страницу.'
      case 404: return 'Объект не найден. Обновите страницу.'
      case 409: return labels.versionConflict
      case 413: return 'Слишком много данных для одного запроса.'
      case 429: return 'Слишком много запросов. Повторите попытку чуть позже.'
      default: return 'Сервис не смог выполнить действие. Повторите попытку.'
    }
  }
  if (error instanceof Error && error.name === 'TimeoutError') return 'Сервер долго не отвечает. Повторите попытку.'
  return 'Не удалось связаться с Frakeeper. Проверьте подключение.'
}
