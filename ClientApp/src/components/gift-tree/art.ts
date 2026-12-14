// Árbol de regalos — arte compartido (A2). Lo usan el panel, la página pública y el overlay.
// layout.json lo genera .dev/tools/gift_tree_art.py a partir de las imágenes originales:
// no editarlo a mano. Coordenadas normalizadas 0..1 respecto de la imagen del árbol.
import layoutJson from './layout.json';

export type GiftSize = 'small' | 'medium' | 'large' | 'giant';
export type Zone = 'tree' | 'under' | 'room' | 'sack';

interface TreeLayout {
    slots: [number, number][];
    star: [number, number];
    under: [number, number][];
    /** izquierda, punta, derecha, base (donde apoya el tronco) */
    box: [number, number, number, number];
}
export interface SceneLayout { x: number; floor: number; height: number; aspect: number }

export const layout = layoutJson as unknown as {
    version: number;
    treeAspect: number;
    trees: Record<string, TreeLayout>;
    scenes: Record<string, SceneLayout>;
};

const BASE = '/gift-tree';
export const treeUrl = (key: string, thumb = false) => `${BASE}/trees/${thumb ? 'thumbs/' : ''}${key}.webp`;
export const sceneUrl = (key: string, thumb = false) => `${BASE}/scenes/${thumb ? 'thumbs/' : ''}${key}.webp`;

export const treeLayout = (key: string): TreeLayout => layout.trees[key] ?? layout.trees.classic;
export const sceneLayout = (key: string): SceneLayout => layout.scenes[key] ?? layout.scenes.cabin;

/** Mismas claves que GiftTreeCatalog.Ornaments / Wraps del backend. */
export const ORNAMENTS = [
    'ball-red', 'ball-gold', 'ball-blue', 'ball-striped', 'ball-silver', 'bell',
    'mini-star', 'candy-cane', 'gingerbread', 'snowflake', 'heart', 'pinecone',
] as const;
export const WRAPS = ['wrap-red', 'wrap-green', 'wrap-blue', 'wrap-gold', 'wrap-candy', 'wrap-purple', 'wrap-silver', 'wrap-kraft'] as const;
export const DECORATIONS = [
    'garland', 'stockings', 'candles', 'wreath', 'snowman', 'reindeer', 'elf', 'train', 'gingerbread', 'fireplace', 'lights', 'snow',
] as const;

/** Escala de cada tamaño respecto del pequeño. */
export const SIZE_SCALE: Record<GiftSize, number> = { small: 1, medium: 1.25, large: 1.5, giant: 2.1 };

/** Tamaño según la propina en USD y los umbrales del evento (igual que GiftTreeRules.Size). */
export function giftSize(usd: number, ev: { sizeMediumUsd: number; sizeLargeUsd: number; sizeGiantUsd: number }): GiftSize {
    if (usd >= ev.sizeGiantUsd) return 'giant';
    if (usd >= ev.sizeLargeUsd) return 'large';
    if (usd >= ev.sizeMediumUsd) return 'medium';
    return 'small';
}

/** Desfase estable por lugar para que las animaciones no vayan todas al mismo tiempo. */
export const phase = (n: number) => `${((n * 0.37) % 1.6).toFixed(2)}s`;
