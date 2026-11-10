<?php

namespace App\Mail;

use Illuminate\Bus\Queueable;
use Illuminate\Mail\Mailable;
use Illuminate\Mail\Mailables\Content;
use Illuminate\Mail\Mailables\Envelope;
use Illuminate\Queue\SerializesModels;

/** Aviso al administrador y al cobrador de la vivienda: una familia mandó un reporte. */
class NuevoReporteMail extends Mailable
{
    use Queueable, SerializesModels;

    public function __construct(
        public readonly string $name,
        public readonly string $tipo,
        public readonly string $familia,
        public readonly string $ubicacion,
        public readonly string $descripcion,
    ) {}

    public function envelope(): Envelope
    {
        return new Envelope(subject: "SINAGUA: nuevo reporte ({$this->tipo})");
    }

    public function content(): Content
    {
        return new Content(view: 'mail.nuevo-reporte', text: 'mail.nuevo-reporte-text');
    }
}
