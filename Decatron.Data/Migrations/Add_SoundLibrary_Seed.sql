-- Biblioteca de sonidos (F1): categorías (20) y estados de ánimo (8) iniciales del tenant de Decatron (id 1).
-- Los edita un admin después. Otros tenants: el código usa esta misma lista si no tienen las suyas.
-- Idempotente: no pisa nombres ni el orden que un admin ya haya cambiado.
BEGIN;
SET LOCAL app.tenant_id = '1';
INSERT INTO sound_library_tags (tenant_id, kind, slug, name_es, name_en, sort_order) VALUES
    (1, 'category', 'memes', 'Memes', 'Memes', 0),
    (1, 'category', 'reactions', 'Reacciones', 'Reactions', 1),
    (1, 'category', 'laughs', 'Risas', 'Laughs', 2),
    (1, 'category', 'applause', 'Aplausos y celebración', 'Applause and celebration', 3),
    (1, 'category', 'fails', 'Fallos y errores', 'Fails and errors', 4),
    (1, 'category', 'scares', 'Sustos', 'Scares', 5),
    (1, 'category', 'effects', 'Efectos', 'Effects', 6),
    (1, 'category', 'explosions', 'Explosiones', 'Explosions', 7),
    (1, 'category', 'voices', 'Voces y frases', 'Voices and quotes', 8),
    (1, 'category', 'music', 'Música corta', 'Short music', 9),
    (1, 'category', 'instruments', 'Instrumentos', 'Instruments', 10),
    (1, 'category', 'animals', 'Animales', 'Animals', 11),
    (1, 'category', 'games', 'Videojuegos', 'Video games', 12),
    (1, 'category', 'anime', 'Anime', 'Anime', 13),
    (1, 'category', 'movies', 'Películas y series', 'Movies and TV', 14),
    (1, 'category', 'sports', 'Deportes', 'Sports', 15),
    (1, 'category', 'cartoons', 'Caricaturas', 'Cartoons', 16),
    (1, 'category', 'notifications', 'Notificaciones', 'Notifications', 17),
    (1, 'category', 'ambient', 'Ambiente', 'Ambient', 18),
    (1, 'category', 'season', 'Temporada', 'Seasonal', 19),
    (1, 'mood', 'happy', 'Feliz', 'Happy', 0),
    (1, 'mood', 'party', 'Fiesta', 'Party', 1),
    (1, 'mood', 'surprised', 'Sorprendido', 'Surprised', 2),
    (1, 'mood', 'angry', 'Enojado', 'Angry', 3),
    (1, 'mood', 'sad', 'Triste', 'Sad', 4),
    (1, 'mood', 'scared', 'Asustado', 'Scared', 5),
    (1, 'mood', 'funny', 'Gracioso', 'Funny', 6),
    (1, 'mood', 'calm', 'Calmado', 'Calm', 7)
ON CONFLICT (tenant_id, kind, slug) DO NOTHING;
COMMIT;
