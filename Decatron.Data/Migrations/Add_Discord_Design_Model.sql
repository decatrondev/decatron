-- Modelo de OpenRouter para las propuestas de IA del diseñador de servidores de Discord. Se cambia desde /admin/ai-costs.
ALTER TABLE decatron_ai_global_config
    ADD COLUMN IF NOT EXISTS discord_design_model VARCHAR(120) NOT NULL DEFAULT 'deepseek/deepseek-v4.1-flash';
