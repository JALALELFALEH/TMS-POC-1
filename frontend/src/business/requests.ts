import { useCallback, useEffect, useRef, useState } from 'react'
import { api, ApiError } from '../accessApi'

export type Denied = (error: ApiError) => void
export function errorText(error: unknown) {
  if (!(error instanceof ApiError)) return 'Connexion interrompue. Vérifiez le service et réessayez.'
  if (error.status === 400) return 'La demande est invalide. Vérifiez les champs indiqués.'
  if (error.status === 401) return 'Votre session a expiré. Reconnectez-vous.'
  if (error.status === 403) return 'Accès refusé. Vos droits ou les fonctionnalités de cette entreprise ont changé.'
  if (error.status === 404) return 'Enregistrement introuvable ou inaccessible.'
  if (error.status === 409) {
    if (error.title.includes('idempotency key')) return 'Cette clé est déjà liée à une autre demande. Vérifiez l’opération avant de continuer.'
    if (error.title.includes('inactive')) return 'Ce client est inactif. Sélectionnez un client actif.'
    if (error.title.includes('exhausted')) return 'La numérotation de cette année est épuisée.'
    if (error.title.includes('reference')) return 'Cette référence existe déjà.'
    return 'Conflit : les données ont changé. Actualisez la version du serveur avant de réessayer.'
  }
  if (error.status === 429) return 'Trop de tentatives. Attendez avant de réessayer.'
  if (error.status >= 500) return 'Service momentanément indisponible. Réessayez après rétablissement.'
  return 'La demande n’a pas abouti.'
}

export function useQuery<T>(path: string | null, denied?: Denied) {
  const [result, setResult] = useState<{ path: string; value?: T; error?: unknown } | null>(null)
  const [revision, setRevision] = useState(0)
  const revalidate = useCallback(() => { setRevision(value => value + 1) }, [])
  const reload = useCallback(() => { setResult(null); revalidate() }, [revalidate])
  useEffect(() => {
    if (!path) return
    const controller = new AbortController()
    void api<T>(path, 'GET', undefined, { signal: controller.signal }).then(value => {
      if (!controller.signal.aborted) setResult({ path, value })
    }).catch((error: unknown) => {
      if (controller.signal.aborted) return
      setResult({ path, error })
      if (error instanceof ApiError && (error.status === 401 || error.status === 403)) denied?.(error)
    })
    return () => controller.abort()
  }, [path, revision, denied])
  return { result: result?.path === path ? result : null, reload, revalidate }
}

export function useAction(denied: Denied) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<unknown>()
  const active = useRef(false)
  const running = useRef(false)
  useEffect(() => {
    active.current = true
    return () => { active.current = false }
  }, [])
  async function run<T>(work: () => Promise<T>, success: (value: T) => void) {
    if (running.current) return
    running.current = true
    setBusy(true)
    setError(undefined)
    try {
      const value = await work()
      if (active.current) success(value)
    } catch (failure) {
      if (!active.current) return
      setError(failure)
      if (failure instanceof ApiError && [401, 403].includes(failure.status)) denied(failure)
    } finally {
      running.current = false
      if (active.current) setBusy(false)
    }
  }
  return { busy, error, run }
}
