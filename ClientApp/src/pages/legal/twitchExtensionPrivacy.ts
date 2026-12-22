import type { TermsDoc } from './soundLibraryTerms';

// Privacidad y uso de la extensión oficial de Twitch. Tiene que decir lo mismo que hace el backend
// (TwitchExtensionController, SoundExtensionService, tabla sound_board_plays): si cambia qué se guarda, cambiar aquí.

const es: TermsDoc = {
    title: 'Privacidad de la extensión de Twitch',
    subtitle: 'Decatron Hub — el tablero de sonidos del canal, sobre el video y en el celular',
    updated: 'Última actualización: diciembre de 2026',
    intro: [
        'Esta página explica qué datos usa la extensión Decatron Hub cuando la abres en un canal de Twitch, para qué y quién los ve. Complementa la Política de Privacidad y los Términos y Condiciones de Decatron.',
        'En corto: ver y escuchar los sonidos no necesita que digas quién eres. Solo si quieres pedir un sonido, Twitch te pregunta si compartes tu identidad con la extensión.',
    ],
    sections: [
        {
            id: 'responsable',
            title: '1. Quién es responsable',
            paragraphs: ['Anthony Adrian Chaparro Salas (RUC 10705423950), Lima, Perú. Correo: support@decatron.net. Decatron no es parte de Twitch ni está respaldado por Twitch.'],
        },
        {
            id: 'ver-y-escuchar',
            title: '2. Al ver y escuchar',
            paragraphs: ['Twitch le entrega a la extensión un pase firmado que usamos para saber qué tablero mostrar. Trae:'],
            items: [
                'el canal en el que estás;',
                'tu rol ahí (espectador, moderador o el propio canal);',
                'un identificador opaco de Twitch, que no dice quién eres. No lo guardamos.',
            ],
            after: ['La extensión no usa cookies. Solo si un pago con Bits no se pudo entregar, guarda su comprobante en tu navegador hasta que suene. No lleva publicidad ni herramientas de seguimiento. Como en cualquier sitio web, nuestro servidor anota en sus registros técnicos la dirección IP y el tipo de navegador de cada conexión, para seguridad y para resolver fallos.'],
        },
        {
            id: 'pedir',
            title: '3. Al pedir un sonido',
            paragraphs: ['Solo si aceptas compartir tu identidad o usas Bits, Twitch nos da tu ID de usuario. Con él le consultamos a Twitch tu nombre de usuario y si estás baneado o silenciado en ese canal, y revisamos si cumples el rol que pide el streamer (por ejemplo, seguidor o suscriptor).'],
            items: [
                'Guardamos de cada pedido: tu ID y nombre de usuario de Twitch, el canal, el sonido, la fecha y la hora, tu rol en el canal y si sonó o por qué no.',
                'Lo usamos para aplicar las esperas y los límites del streamer, evitar abusos y mostrar la actividad del tablero.',
                'Si usas Bits, el cobro lo hace Twitch. Nosotros recibimos su comprobante y guardamos su número, tu ID y nombre de usuario, el canal, el sonido, la cantidad de Bits, la fecha y si sonó, para no hacerlo sonar dos veces y resolver reclamos.',
                'No recibimos tu correo, tu contraseña ni tus datos de pago.',
            ],
        },
        {
            id: 'quien-lo-ve',
            title: '4. Quién lo ve',
            items: [
                'El streamer del canal y las personas a las que dio acceso a su panel de Decatron ven quién pidió cada sonido.',
                'Si el canal tiene encendido su ranking de sonidos, tu nombre de usuario y cuántos sonidos pediste pueden aparecer en la página pública del canal. El streamer puede ocultar a una persona, y tú puedes pedírselo a él o a nosotros.',
                'No vendemos estos datos ni los compartimos con fines publicitarios.',
            ],
        },
        {
            id: 'cuanto-tiempo',
            title: '5. Cuánto tiempo y cómo borrarlos',
            items: [
                'Los pedidos se conservan mientras la cuenta del canal esté activa en Decatron.',
                'Puedes dejar de compartir tu identidad cuando quieras desde Twitch. Eso no borra los pedidos anteriores.',
                'Para ver, corregir o borrar tus datos, escribe a support@decatron.net con tu nombre de usuario de Twitch. Los borramos en un máximo de 30 días.',
            ],
        },
        {
            id: 'uso',
            title: '6. Uso de la extensión',
            items: [
                'El streamer decide qué sonidos se ven, cuáles se pueden pedir, quién puede pedirlos y cada cuánto. Un pedido puede no sonar si el tablero está en pausa o llegaste a un límite.',
                'No intentes saltarte las esperas, los límites ni un baneo del canal.',
                'La extensión es para mayores de 13 años, igual que Twitch. Los sonidos marcados para mayores de 18 no aparecen en ella.',
                'Si un sonido usa una obra tuya sin permiso, puedes pedir su retiro en decatron.net/retiro-sonidos.',
            ],
        },
        {
            id: 'cambios',
            title: '7. Cambios',
            paragraphs: ['Si cambia lo que hace la extensión con tus datos, actualizamos esta página y su fecha.'],
        },
    ],
};

const en: TermsDoc = {
    title: 'Twitch extension privacy',
    subtitle: 'Decatron Hub — the channel sound board, over the video and on your phone',
    updated: 'Last updated: December 2026',
    intro: [
        'This page explains what data the Decatron Hub extension uses when you open it on a Twitch channel, what for, and who sees it. It complements the Decatron Privacy Policy and Terms and Conditions.',
        'In short: you can see and listen to the sounds without saying who you are. Only if you want to request a sound does Twitch ask whether you share your identity with the extension.',
    ],
    sections: [
        {
            id: 'controller',
            title: '1. Who is responsible',
            paragraphs: ['Anthony Adrian Chaparro Salas (RUC 10705423950), Lima, Peru. Email: support@decatron.net. Decatron is not part of Twitch and is not endorsed by Twitch.'],
        },
        {
            id: 'viewing',
            title: '2. When you view and listen',
            paragraphs: ['Twitch gives the extension a signed pass that we use to know which board to show. It contains:'],
            items: [
                'the channel you are on;',
                'your role there (viewer, moderator or the channel itself);',
                'an opaque Twitch identifier that does not say who you are. We do not store it.',
            ],
            after: ['The extension uses no cookies. Only if a Bits payment could not be delivered, it keeps its receipt in your browser until the sound plays. It carries no advertising or tracking tools. Like any website, our server writes the IP address and browser type of each connection to its technical logs, for security and troubleshooting.'],
        },
        {
            id: 'requesting',
            title: '3. When you request a sound',
            paragraphs: ['Only if you agree to share your identity or use Bits, Twitch gives us your user ID. With it we ask Twitch for your username and whether you are banned or timed out on that channel, and we check whether you meet the role the streamer requires (for example, follower or subscriber).'],
            items: [
                'For each request we store: your Twitch user ID and username, the channel, the sound, the date and time, your role on the channel, and whether it played or why it did not.',
                'We use it to apply the streamer’s cooldowns and limits, prevent abuse and show the activity of the board.',
                'If you use Bits, Twitch handles the charge. We receive its receipt and store its number, your user ID and username, the channel, the sound, the number of Bits, the date and whether it played, so it never plays twice and we can resolve claims.',
                'We do not receive your email, password or payment details.',
            ],
        },
        {
            id: 'who-sees-it',
            title: '4. Who sees it',
            items: [
                'The channel’s streamer, and the people they gave access to their Decatron dashboard, see who requested each sound.',
                'If the channel has its sound ranking turned on, your username and how many sounds you requested may appear on the channel’s public page. The streamer can hide a person, and you can ask them or us to do it.',
                'We do not sell this data or share it for advertising purposes.',
            ],
        },
        {
            id: 'retention',
            title: '5. How long, and how to delete it',
            items: [
                'Requests are kept while the channel’s Decatron account is active.',
                'You can stop sharing your identity at any time from Twitch. That does not delete earlier requests.',
                'To see, correct or delete your data, write to support@decatron.net with your Twitch username. We delete it within 30 days.',
            ],
        },
        {
            id: 'use',
            title: '6. Using the extension',
            items: [
                'The streamer decides which sounds are shown, which can be requested, who can request them and how often. A request may not play if the board is paused or you reached a limit.',
                'Do not try to get around the cooldowns, the limits or a channel ban.',
                'The extension is for people over 13, like Twitch. Sounds marked 18+ do not appear in it.',
                'If a sound uses your work without permission, you can request its removal at decatron.net/sound-takedown.',
            ],
        },
        {
            id: 'changes',
            title: '7. Changes',
            paragraphs: ['If what the extension does with your data changes, we update this page and its date.'],
        },
    ],
};

export const TWITCH_EXTENSION_PRIVACY: Record<'es' | 'en', TermsDoc> = { es, en };
