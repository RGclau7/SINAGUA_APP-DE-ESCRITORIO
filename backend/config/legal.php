<?php

/*
 * Avisos de privacidad y acuerdo con los comités.
 *
 * Se aceptan una sola vez por cuenta, la primera vez que entra. La versión queda guardada como
 * constancia de qué texto aceptó cada quien (súbela cuando cambies un texto).
 */
return [
    // Sin aceptar, la API no entrega datos (solo deja ver quién soy, aceptar y salir).
    'exigir' => (bool) env('LEGAL_EXIGIR', true),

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
