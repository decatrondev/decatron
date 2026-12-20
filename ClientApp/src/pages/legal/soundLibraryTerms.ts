// Términos de la biblioteca de sonidos de Decatron. Cada cuenta los acepta antes de subir o publicar.
// Al cambiar el texto: subir TERMS_VERSION aquí y SoundLibraryRules.TermsVersion en el backend (deben coincidir);
// a todos se les vuelve a pedir que acepten. Plan: .dev/plans/biblioteca-sonidos/PLAN.md.

export const TERMS_VERSION = '2026-12-19';

export interface TermsSection {
    id: string;
    title: string;
    paragraphs?: string[];
    items?: string[];
    after?: string[];
}

export interface TermsDoc {
    title: string;
    subtitle: string;
    updated: string;
    intro: string[];
    sections: TermsSection[];
}

const es: TermsDoc = {
    title: 'Términos de la biblioteca de sonidos',
    subtitle: 'Decatron — Sound Alerts y biblioteca de sonidos para Twitch y Kick',
    updated: `Versión ${TERMS_VERSION} · Última actualización: diciembre de 2026`,
    intro: [
        'Estos términos regulan el uso de la biblioteca de sonidos de Decatron: subir archivos, publicarlos para que otros streamers los usen, agregar a tu tablero sonidos de otras personas y pedir que se retire un sonido. Complementan los Términos y condiciones generales de Decatron y la Política de privacidad, que siguen vigentes en todo lo que aquí no se diga.',
        'Para subir o publicar en la biblioteca tienes que aceptar estos términos. Los acepta el dueño de la cuenta (no un moderador), porque es quien responde por lo que se sube desde su canal.',
    ],
    sections: [
        {
            id: 'definiciones',
            title: '1. Definiciones',
            items: [
                '«Biblioteca»: el conjunto de sonidos disponibles en Decatron, formado por los sonidos de Decatron y los que suben los streamers.',
                '«Sonido»: cualquier archivo de la biblioteca, sea audio, video, imagen o GIF, junto con su nombre, categoría, etiquetas y demás datos.',
                '«Sonidos de Decatron»: los que agrega Decatron, de dominio público (CC0) o con licencia que permite este uso, con su fuente registrada.',
                '«Autor»: la cuenta de streamer que subió un sonido a la biblioteca.',
                '«Privado»: un sonido que solo ve y usa la cuenta que lo subió. Todo lo que se sube nace privado.',
                '«Público»: un sonido que el autor decidió publicar y que cualquier streamer de Decatron puede encontrar y agregar a su tablero.',
                '«Tablero»: los botones de sonido de un canal, organizados en perfiles, que sus espectadores pueden pedir.',
                '«Retiro»: el proceso por el cual quien dice ser dueño de los derechos de un sonido pide que se quite.',
            ],
        },
        {
            id: 'aceptacion',
            title: '2. Aceptación y versiones',
            paragraphs: [
                'Aceptas estos términos al marcar la casilla de aceptación en el panel de Sound Alerts. Guardamos qué versión aceptaste, en qué idioma y cuándo.',
                'Si cambiamos estos términos publicaremos una versión nueva con su fecha. Para seguir subiendo o publicando tendrás que aceptar la versión nueva. Lo que ya está en tu tablero sigue funcionando mientras tanto.',
                'Estos términos se publican en español e inglés. Si hubiera diferencias entre las dos versiones, manda la versión en español.',
            ],
        },
        {
            id: 'que-puedes-subir',
            title: '3. Qué puedes subir',
            paragraphs: [
                'Puedes subir sonidos (mp3, wav, ogg, m4a, aac), videos (mp4, webm, mov, mkv), imágenes (png, jpg, webp, svg) y GIF. Lo que subes ocupa el espacio de tu galería, según tu plan, igual que hoy.',
                'Para publicar un archivo en la biblioteca hay límites técnicos iguales para todos, que no dependen del plan:',
            ],
            items: [
                'Sonidos: hasta 30 segundos y 5 MB.',
                'Videos: hasta 30 segundos y 50 MB.',
                'Imágenes y GIF: hasta 5 MB.',
                'Hasta 30 publicaciones por cuenta cada 24 horas.',
            ],
            after: [
                'Lo que mantienes privado conserva los límites de subida de tu galería.',
                'Cuando subes un sonido nuevo a la biblioteca, Decatron iguala su volumen y recorta el silencio del principio para que todos suenen parejo. Esto modifica la copia guardada en Decatron, no el archivo de tu computadora. Los archivos que ya tenías en tu galería antes de la biblioteca no se modifican.',
            ],
        },
        {
            id: 'responsabilidad',
            title: '4. Tu responsabilidad sobre lo que subes',
            paragraphs: [
                'Eres el único responsable de lo que subes y publicas. Decatron no revisa los archivos antes de que se suban ni antes de que se publiquen: solo aplica los límites técnicos.',
                'Al subir un archivo declaras que tienes derecho a usarlo en tus transmisiones. Al publicarlo, además, marcas la casilla en la que declaras que tienes derecho a compartirlo con otros streamers en los términos de la sección 6. Si no estás seguro de tener ese derecho, mantenlo privado o no lo subas.',
                'Tener un archivo, haberlo descargado de internet o que sea «muy corto» no significa tener derechos sobre él. Fragmentos de canciones, películas, series, videojuegos, anime o programas de televisión suelen tener dueño.',
            ],
        },
        {
            id: 'prohibido',
            title: '5. Contenido que no está permitido',
            paragraphs: ['No puedes subir ni publicar:'],
            items: [
                'Contenido sobre el que no tienes derechos, o que infringe derechos de autor, marcas u otros derechos de terceros.',
                'Contenido que incita al odio o a la violencia, o que ataca a personas por su origen, religión, género, orientación sexual, discapacidad u otra condición.',
                'Acoso, amenazas o contenido dirigido contra una persona concreta.',
                'Contenido sexual explícito, y cualquier contenido sexual que involucre a menores de edad.',
                'Violencia gráfica real, autolesiones o actividades ilegales.',
                'Datos personales de otras personas (nombres completos, direcciones, teléfonos, documentos), o la voz o imagen de una persona sin su permiso.',
                'Grabaciones hechas para hacerse pasar por otra persona, por Decatron, por Twitch o por Kick.',
                'Sonidos pensados para dañar la audición o para molestar (volumen extremo, frecuencias agudas, ruido sostenido).',
                'Archivos con código malicioso o archivos que no son lo que dicen ser.',
                'Contenido que, al sonar en tu transmisión, viole las normas de Twitch o de Kick.',
            ],
            after: [
                'El lenguaje fuerte o el contenido para adultos que sí está permitido en tu plataforma debe marcarse como «+18». Los sonidos +18 están ocultos por defecto en la biblioteca y cada streamer decide si quiere verlos.',
            ],
        },
        {
            id: 'licencia',
            title: '6. Permiso que das al publicar',
            paragraphs: [
                'Sigues siendo el dueño de lo que subes; Decatron no se queda con tus derechos.',
                'Para que la biblioteca funcione, al subir un archivo le das a Decatron un permiso gratuito, no exclusivo y mundial para guardarlo, procesarlo (sección 3) y reproducirlo en tu canal y en tus overlays.',
                'Al publicarlo, además, das a Decatron y a los demás streamers que usan Decatron un permiso gratuito, no exclusivo y mundial para mostrarlo en la biblioteca, agregarlo a sus tableros y reproducirlo en sus transmisiones, incluidas las repeticiones (VOD) y los clips que se generen de ellas.',
                'Si vuelves a poner privado o borras un sonido que publicaste, deja de aparecer en la biblioteca, pero los streamers que ya lo habían agregado a su tablero pueden seguir usándolo. Solo un retiro confirmado (sección 9) lo quita de todos los tableros.',
                'Decatron muestra tu nombre como autor y cuántas veces se usaron tus sonidos. Publicar no da derecho a ningún pago.',
            ],
        },
        {
            id: 'sonidos-decatron',
            title: '7. Sonidos de Decatron y de otros streamers',
            paragraphs: [
                'Los sonidos de Decatron son de dominio público (CC0) o tienen una licencia que permite este uso; guardamos de dónde salió cada uno. Puedes usarlos en tus transmisiones dentro de Decatron.',
                'Los sonidos públicos de otros streamers los publicó su autor bajo su responsabilidad. Decatron no garantiza que el autor tenga los derechos que declaró. Si un sonido que agregaste a tu tablero se retira, desaparecerá de tu tablero y te avisaremos.',
                'Twitch, Kick u otros servicios pueden silenciar partes de tus repeticiones o tomar otras medidas por el audio de tu transmisión, con independencia de Decatron. En la guía del módulo explicamos cómo enviar las alertas por otra pista de audio en OBS para que no queden en tus repeticiones.',
            ],
        },
        {
            id: 'espectadores',
            title: '8. Cómo piden sonidos tus espectadores',
            paragraphs: [
                'Tus espectadores pueden pedir los sonidos de tu tablero de las formas que tú actives: recompensas de puntos de canal de Twitch y Kick, el comando de chat, propinas, la página pública de tu canal y la extensión de Decatron en Twitch. Tú decides quién puede pedir cada sonido, cuánto cuesta, los tiempos de espera y los demás ajustes.',
                'Las propinas se rigen por los términos de Tips de Decatron y por los del medio de pago. Los puntos de canal y los Bits se rigen por las reglas de Twitch y de Kick. Cuando la extensión de Twitch permita Bits, solo se podrán usar para efectos cortos, nunca para música ni canciones.',
                'Tus moderadores y Lead Moderators pueden saltar un sonido, pausar la cola y vaciarla.',
            ],
        },
        {
            id: 'retiros',
            title: '9. Pedidos de retiro por derechos de autor',
            paragraphs: [
                'Quien crea ser dueño de los derechos de un sonido de la biblioteca puede pedir que se retire con el formulario público de Decatron (decatron.net/retiro-sonidos), sin necesidad de tener cuenta. Debe indicar su nombre, un correo de contacto, un enlace a la obra original y una declaración de que es el dueño o actúa en su nombre. Hay un tope diario de pedidos por correo.',
                'El proceso es así:',
            ],
            items: [
                'Le mandamos un correo a quien pide el retiro para que lo confirme. Cuando lo confirma, el sonido se oculta de la biblioteca, pero sigue funcionando en los tableros que ya lo tenían mientras se resuelve.',
                'Le avisamos al autor en su panel y, si lo tiene conectado, por Discord.',
                'El autor tiene 14 días para apelar, explicando por qué tiene derecho a usar el sonido.',
                'Si no apela en ese plazo, el retiro queda firme.',
                'Si apela, un administrador de Decatron revisa el caso y decide.',
                'Si el retiro se confirma, el sonido se quita de todos los tableros y se avisa a cada streamer que lo tenía.',
                'Si el retiro se rechaza, el sonido vuelve a la biblioteca.',
            ],
            after: [
                'Los datos del formulario se usan solo para tramitar el pedido. Un pedido falso o hecho de mala fe puede rechazarse, y quien lo hace puede quedar sin poder enviar más pedidos.',
            ],
        },
        {
            id: 'regla-tres',
            title: '10. Regla de los tres retiros',
            paragraphs: [
                'Cada retiro confirmado de un sonido tuyo cuenta durante 12 meses. Si una cuenta acumula 3 retiros confirmados vigentes, pierde el permiso de publicar sonidos en la biblioteca. Puede seguir usando sus sonidos privados y los de la biblioteca en su tablero.',
            ],
        },
        {
            id: 'reportes',
            title: '11. Reportes de contenido',
            paragraphs: [
                'Cualquier persona puede reportar un sonido por contenido que no está permitido (sección 5), aunque no sea un tema de derechos de autor. Un administrador de Decatron revisa cada reporte.',
                'Decatron puede ocultar o quitar un sonido, quitarle o ponerle la marca «+18», cambiarle la categoría, y suspender el permiso de publicar de una cuenta, cuando el contenido incumpla estos términos o las normas de Twitch o Kick. En casos graves o urgentes podemos hacerlo sin aviso previo. Cuando quitemos algo de tu tablero te avisaremos.',
            ],
        },
        {
            id: 'limites',
            title: '12. Límites por plan',
            paragraphs: [
                'Subir, publicar y guardar favoritos no tienen tope en ningún plan. La cantidad de sonidos activos en el tablero, la cantidad de perfiles y el espacio de la galería dependen del plan y están publicados en la página de Supporters. Los planes solo cambian cantidades: nunca bloquean la función.',
            ],
        },
        {
            id: 'datos',
            title: '13. Datos que guardamos',
            paragraphs: ['Para que la biblioteca funcione guardamos:'],
            items: [
                'Los archivos que subes y sus datos (nombre, tipo, duración, tamaño, categoría, etiquetas, si es público o privado, si es +18).',
                'Quién es el autor de cada sonido y cuántas veces se usó, se agregó a tableros y se guardó como favorito.',
                'Cada pedido de sonido en tu canal: qué sonido, quién lo pidió, cuándo, desde qué plataforma y por qué medio, y si sonó o por qué no. Con eso se arman la actividad, el ranking y las estadísticas de tu canal.',
                'La aceptación de estos términos (versión, idioma y fecha).',
                'Los pedidos de retiro y reportes, con lo que se resolvió.',
            ],
            after: [
                'El tratamiento de estos datos sigue la Política de privacidad de Decatron.',
            ],
        },
        {
            id: 'garantias',
            title: '14. Disponibilidad y garantías',
            paragraphs: [
                'La biblioteca se ofrece tal como está. Puede tener interrupciones, errores o cambios. Decatron puede modificar, limitar o retirar la biblioteca o cualquiera de sus funciones.',
                'Decatron no garantiza que un sonido de otro streamer sea legal en tu país ni que sea aceptado por Twitch, Kick u otro servicio. La limitación de responsabilidad de los Términos y condiciones generales también aplica aquí.',
            ],
        },
        {
            id: 'ley',
            title: '15. Legislación aplicable',
            paragraphs: [
                'Estos términos se rigen por las leyes de la República del Perú, igual que los Términos y condiciones generales de Decatron.',
            ],
        },
        {
            id: 'contacto',
            title: '16. Contacto',
            paragraphs: ['Para dudas sobre estos términos, escribe a support@decatron.net.'],
        },
    ],
};

const en: TermsDoc = {
    title: 'Sound library terms',
    subtitle: 'Decatron — Sound Alerts and sound library for Twitch and Kick',
    updated: `Version ${TERMS_VERSION} · Last updated: December 2026`,
    intro: [
        'These terms govern the use of the Decatron sound library: uploading files, publishing them so other streamers can use them, adding other people\'s sounds to your board and requesting that a sound be taken down. They complement Decatron\'s general Terms and Conditions and Privacy Policy, which remain in force for everything not covered here.',
        'You must accept these terms to upload or publish to the library. They are accepted by the account owner (not a moderator), because the owner is responsible for what is uploaded from their channel.',
    ],
    sections: [
        {
            id: 'definiciones',
            title: '1. Definitions',
            items: [
                '"Library": all the sounds available in Decatron, made up of Decatron\'s sounds and those uploaded by streamers.',
                '"Sound": any file in the library, whether audio, video, image or GIF, together with its name, category, tags and other data.',
                '"Decatron sounds": those added by Decatron, in the public domain (CC0) or under a license that allows this use, with their source recorded.',
                '"Author": the streamer account that uploaded a sound to the library.',
                '"Private": a sound only seen and used by the account that uploaded it. Everything uploaded starts private.',
                '"Public": a sound the author chose to publish, which any Decatron streamer can find and add to their board.',
                '"Board": a channel\'s sound buttons, organized in profiles, that its viewers can request.',
                '"Takedown": the process by which someone claiming to own the rights to a sound asks for it to be removed.',
            ],
        },
        {
            id: 'aceptacion',
            title: '2. Acceptance and versions',
            paragraphs: [
                'You accept these terms by ticking the acceptance box in the Sound Alerts panel. We record which version you accepted, in which language and when.',
                'If we change these terms we will publish a new dated version. To keep uploading or publishing you will need to accept the new version. Whatever is already on your board keeps working in the meantime.',
                'These terms are published in Spanish and English. If the two versions differ, the Spanish version prevails.',
            ],
        },
        {
            id: 'que-puedes-subir',
            title: '3. What you can upload',
            paragraphs: [
                'You can upload sounds (mp3, wav, ogg, m4a, aac), videos (mp4, webm, mov, mkv), images (png, jpg, webp, svg) and GIFs. Uploads use your gallery storage, according to your plan, same as today.',
                'Publishing a file to the library has technical limits that are the same for everyone, regardless of plan:',
            ],
            items: [
                'Sounds: up to 30 seconds and 5 MB.',
                'Videos: up to 30 seconds and 50 MB.',
                'Images and GIFs: up to 5 MB.',
                'Up to 30 publications per account every 24 hours.',
            ],
            after: [
                'What you keep private keeps your gallery\'s upload limits.',
                'When you upload a new sound to the library, Decatron evens out its volume and trims the silence at the start so all sounds play at a similar level. This changes the copy stored in Decatron, not the file on your computer. Files that were already in your gallery before the library are not changed.',
            ],
        },
        {
            id: 'responsabilidad',
            title: '4. Your responsibility for what you upload',
            paragraphs: [
                'You alone are responsible for what you upload and publish. Decatron does not review files before they are uploaded or published: it only applies the technical limits.',
                'By uploading a file you state that you have the right to use it in your streams. When publishing it, you also tick the box stating that you have the right to share it with other streamers under section 6. If you are not sure you have that right, keep it private or do not upload it.',
                'Having a file, having downloaded it from the internet or it being "very short" does not mean you hold rights to it. Clips of songs, movies, series, video games, anime or TV shows usually have an owner.',
            ],
        },
        {
            id: 'prohibido',
            title: '5. Content that is not allowed',
            paragraphs: ['You may not upload or publish:'],
            items: [
                'Content you do not hold the rights to, or that infringes copyright, trademarks or other third-party rights.',
                'Content that incites hatred or violence, or attacks people because of their origin, religion, gender, sexual orientation, disability or any other condition.',
                'Harassment, threats or content aimed at a specific person.',
                'Explicit sexual content, and any sexual content involving minors.',
                'Real graphic violence, self-harm or illegal activities.',
                'Other people\'s personal data (full names, addresses, phone numbers, documents), or a person\'s voice or image without their permission.',
                'Recordings made to impersonate another person, Decatron, Twitch or Kick.',
                'Sounds designed to damage hearing or to annoy (extreme volume, high-pitched frequencies, sustained noise).',
                'Files containing malicious code or files that are not what they claim to be.',
                'Content that, when played on your stream, would break Twitch or Kick rules.',
            ],
            after: [
                'Strong language or adult content that your platform does allow must be marked "18+". 18+ sounds are hidden by default in the library and each streamer decides whether to see them.',
            ],
        },
        {
            id: 'licencia',
            title: '6. Permission you grant when publishing',
            paragraphs: [
                'You remain the owner of what you upload; Decatron does not take your rights.',
                'For the library to work, by uploading a file you grant Decatron a free, non-exclusive, worldwide permission to store it, process it (section 3) and play it on your channel and in your overlays.',
                'By publishing it, you also grant Decatron and the other streamers who use Decatron a free, non-exclusive, worldwide permission to show it in the library, add it to their boards and play it on their streams, including replays (VODs) and the clips made from them.',
                'If you make private again or delete a sound you published, it stops appearing in the library, but streamers who had already added it to their board may keep using it. Only a confirmed takedown (section 9) removes it from every board.',
                'Decatron shows your name as the author and how many times your sounds were used. Publishing does not entitle you to any payment.',
            ],
        },
        {
            id: 'sonidos-decatron',
            title: '7. Decatron sounds and other streamers\' sounds',
            paragraphs: [
                'Decatron sounds are in the public domain (CC0) or have a license that allows this use; we record where each one came from. You can use them on your streams within Decatron.',
                'Other streamers\' public sounds were published by their author under their own responsibility. Decatron does not guarantee that the author holds the rights they declared. If a sound you added to your board is taken down, it will disappear from your board and we will let you know.',
                'Twitch, Kick or other services may mute parts of your replays or take other action because of your stream\'s audio, independently of Decatron. The module guide explains how to send alerts to a separate audio track in OBS so they stay out of your replays.',
            ],
        },
        {
            id: 'espectadores',
            title: '8. How your viewers request sounds',
            paragraphs: [
                'Your viewers can request the sounds on your board in the ways you turn on: Twitch and Kick channel point rewards, the chat command, tips, your channel\'s public page and the Decatron extension on Twitch. You decide who can request each sound, how much it costs, the cooldowns and the other settings.',
                'Tips are governed by Decatron\'s Tips terms and by those of the payment provider. Channel points and Bits are governed by Twitch and Kick rules. When the Twitch extension allows Bits, they can only be used for short effects, never for music or songs.',
                'Your moderators and Lead Moderators can skip a sound, pause the queue and clear it.',
            ],
        },
        {
            id: 'retiros',
            title: '9. Copyright takedown requests',
            paragraphs: [
                'Anyone who believes they own the rights to a library sound can ask for it to be taken down using Decatron\'s public form (decatron.net/sound-takedown), without needing an account. They must give their name, a contact email, a link to the original work and a statement that they are the owner or act on the owner\'s behalf. There is a daily cap on requests per email.',
                'The process is:',
            ],
            items: [
                'We email the person who sent the request so they can confirm it. Once confirmed, the sound is hidden from the library, but keeps working on the boards that already had it while the case is resolved.',
                'We notify the author in their panel and, if connected, on Discord.',
                'The author has 14 days to appeal, explaining why they have the right to use the sound.',
                'If there is no appeal within that period, the takedown becomes final.',
                'If the author appeals, a Decatron administrator reviews the case and decides.',
                'If the takedown is confirmed, the sound is removed from every board and each streamer who had it is notified.',
                'If the takedown is rejected, the sound returns to the library.',
            ],
            after: [
                'The form data is used only to process the request. A false or bad-faith request may be rejected, and whoever sent it may be barred from sending more requests.',
            ],
        },
        {
            id: 'regla-tres',
            title: '10. Three-takedown rule',
            paragraphs: [
                'Each confirmed takedown of one of your sounds counts for 12 months. If an account accumulates 3 active confirmed takedowns, it loses permission to publish sounds to the library. It can still use its private sounds and library sounds on its board.',
            ],
        },
        {
            id: 'reportes',
            title: '11. Content reports',
            paragraphs: [
                'Anyone can report a sound for content that is not allowed (section 5), even when it is not a copyright matter. A Decatron administrator reviews every report.',
                'Decatron may hide or remove a sound, add or remove the "18+" mark, change its category and suspend an account\'s permission to publish, when the content breaks these terms or Twitch or Kick rules. In serious or urgent cases we may do so without prior notice. When we remove something from your board we will let you know.',
            ],
        },
        {
            id: 'limites',
            title: '12. Plan limits',
            paragraphs: [
                'Uploading, publishing and saving favorites have no cap on any plan. The number of active sounds on the board, the number of profiles and gallery storage depend on the plan and are published on the Supporters page. Plans only change amounts: they never block the feature.',
            ],
        },
        {
            id: 'datos',
            title: '13. Data we store',
            paragraphs: ['For the library to work we store:'],
            items: [
                'The files you upload and their data (name, type, duration, size, category, tags, whether public or private, whether 18+).',
                'Who authored each sound and how many times it was used, added to boards and saved as a favorite.',
                'Each sound request on your channel: which sound, who requested it, when, from which platform and by which means, and whether it played or why not. This builds your channel\'s activity, ranking and statistics.',
                'Your acceptance of these terms (version, language and date).',
                'Takedown requests and reports, with how they were resolved.',
            ],
            after: [
                'This data is handled according to Decatron\'s Privacy Policy.',
            ],
        },
        {
            id: 'garantias',
            title: '14. Availability and warranties',
            paragraphs: [
                'The library is provided as is. It may have interruptions, errors or changes. Decatron may modify, limit or withdraw the library or any of its features.',
                'Decatron does not guarantee that another streamer\'s sound is legal in your country or accepted by Twitch, Kick or any other service. The limitation of liability in the general Terms and Conditions also applies here.',
            ],
        },
        {
            id: 'ley',
            title: '15. Governing law',
            paragraphs: [
                'These terms are governed by the laws of the Republic of Peru, as are Decatron\'s general Terms and Conditions.',
            ],
        },
        {
            id: 'contacto',
            title: '16. Contact',
            paragraphs: ['For questions about these terms, write to support@decatron.net.'],
        },
    ],
};

export const SOUND_LIBRARY_TERMS: Record<'es' | 'en', TermsDoc> = { es, en };
