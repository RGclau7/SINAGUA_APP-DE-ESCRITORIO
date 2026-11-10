<?php

namespace App\Mail;

use Illuminate\Bus\Queueable;
use Illuminate\Mail\Mailable;
use Illuminate\Mail\Mailables\Content;
use Illuminate\Mail\Mailables\Envelope;
use Illuminate\Queue\SerializesModels;

/** PIN de la app móvil para el administrador o el cobrador (para ver y contestar reportes). */
class StaffPinMail extends Mailable
{
    use Queueable, SerializesModels;

    public function __construct(
        public readonly string $name,
        public readonly string $pin,
        public readonly string $communityName,
    ) {}

    public function envelope(): Envelope
    {
        return new Envelope(subject: 'SINAGUA: tu PIN para la app del celular');
    }

    public function content(): Content
    {
        return new Content(view: 'mail.staff-pin', text: 'mail.staff-pin-text');
    }
}
