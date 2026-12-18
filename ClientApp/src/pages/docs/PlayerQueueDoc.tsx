import { Users } from 'lucide-react';
import { ModuleDoc } from './ModuleDoc';
import type { DocScope } from './registry';

// Cola de jugadores: el texto vive en public/locales/{es,en}/docs-playerqueue.json (una clave por página).
export type PlayerQueueDocPage = 'overview' | 'setup' | 'modes' | 'entry' | 'commands' | 'overlay';

export function PlayerQueueDoc({ page, scope }: { page: PlayerQueueDocPage; scope: DocScope }) {
    return <ModuleDoc ns="docs-playerqueue" page={page} scope={scope} icon={Users} />;
}
