import { TreePine } from 'lucide-react';
import { ModuleDoc } from './ModuleDoc';
import type { DocScope } from './registry';

// Árbol de regalos: el texto vive en public/locales/{es,en}/docs-gifttree.json (una clave por página).
export type GiftTreePage = 'overview' | 'setup' | 'look' | 'moderation' | 'overlay' | 'chat' | 'after';

export function GiftTreeDoc({ page, scope }: { page: GiftTreePage; scope: DocScope }) {
    return <ModuleDoc ns="docs-gifttree" page={page} scope={scope} icon={TreePine} />;
}
