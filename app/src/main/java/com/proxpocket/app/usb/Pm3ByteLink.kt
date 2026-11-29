package com.proxpocket.app.usb

import java.io.Closeable

interface Pm3ByteLink : Closeable {
    fun read(buffer: ByteArray, timeoutMs: Int): Int
    fun write(buffer: ByteArray, length: Int, timeoutMs: Int): Int
}
