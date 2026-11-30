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

    // Quien opera SINAGUA (responsable de la plataforma). Son datos públicos del aviso: si la
    // variable no existe o quedó vacía en el servidor (p. ej. en Render), se usan estos valores
    // para que el aviso nunca salga con huecos.
    'titular' => env('SINAGUA_TITULAR') ?: 'CLAUDIA ABIGAIL RAMIREZ GONZALEZ Y JORDAN CAZARES ELIAS',
    'domicilio' => env('SINAGUA_DOMICILIO') ?: 'San Miguel de Allende, Guanajuato',
    'correo' => env('SINAGUA_CORREO_PRIVACIDAD') ?: 'sinagua.pozo@gmail.com',
    'fecha' => env('SINAGUA_FECHA_AVISO') ?: '30 de noviembre de 2026',
];
