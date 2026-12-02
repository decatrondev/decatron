import { Plug } from 'lucide-react';
import { ModuleDoc } from './ModuleDoc';
import type { DocScope } from './registry';

// Integraciones (decatron.net/integraciones): el texto vive en public/locales/{es,en}/docs-integrations.json.
// «overview» es la página pública y «guide» la guía con sesión.
export function IntegrationsDoc({ scope }: { scope: DocScope }) {
    return <ModuleDoc ns="docs-integrations" page={scope === 'public' ? 'overview' : 'guide'} scope={scope} icon={Plug} />;
}
