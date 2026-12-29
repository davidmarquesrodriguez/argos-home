package app.argos.home.data

import kotlin.random.Random

/**
 * Deals photos in random order like a deck of cards: each one comes out once before any repeats.
 * [recent] is how many of the last ones wait until the end of the next deal, so a photo never
 * lands on a pile where it still is.
 */
class PhotoDeck(private val random: Random = Random.Default, private val recent: Int = 3) {
    private val pending = ArrayDeque<String>()
    private val known = mutableSetOf<String>()
    private val last = ArrayDeque<String>()

    /** The next photo of [ids], which must not be empty. Photos added or deleted meanwhile are taken into account. */
    fun next(ids: List<String>): String {
        val current = ids.toSet()
        pending.retainAll(current)
        known.retainAll(current)
        last.retainAll(current)
        if (pending.isEmpty()) {
            // With few photos fewer wait, or the order would end up being always the same.
            val waiting = last.takeLast(minOf(recent, current.size / 2))
            pending += (current - waiting.toSet()).shuffled(random) + waiting
        } else {
            // Added from the phone halfway through: they get a random place in what is left.
            (current - known).forEach { pending.add(random.nextInt(pending.size + 1), it) }
        }
        known += current

        val id = pending.removeFirst()
        last.remove(id)
        last.addLast(id)
        while (last.size > recent) last.removeFirst()
        return id
    }
}
