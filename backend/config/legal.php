<?php

/*
 * Avisos de privacidad y acuerdo con los comités.
 *
 * Al cambiar un texto de forma importante, sube su versión: a todos se les vuelve a pedir
 * que lo acepten la próxima vez que entren.
 */
return [
    'versiones' => [
        'aviso_privacidad' => 'v1',
        'acuerdo_encargo' => 'v1',
    ],

    // Quien opera SINAGUA (responsable de la plataforma). Llenar en el .env antes de publicar.
    'titular' => env('SINAGUA_TITULAR', '[NOMBRE DEL TITULAR DE SINAGUA]'),
    'domicilio' => env('SINAGUA_DOMICILIO', '[DOMICILIO PARA NOTIFICACIONES]'),
    'correo' => env('SINAGUA_CORREO_PRIVACIDAD', '[CORREO DE CONTACTO]'),
    'fecha' => env('SINAGUA_FECHA_AVISO', '[FECHA DE PUBLICACIÓN]'),
];
