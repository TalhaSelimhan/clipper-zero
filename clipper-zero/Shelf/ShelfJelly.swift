import Foundation

/// How far the notch is bent out of shape by a drag moving sideways, in points.
struct ShelfWobble: Equatable {
    static let none = ShelfWobble(sway: 0, ripple: 0)

    /// How far the bottom edge hangs to one side. The top edge never moves.
    var sway: CGFloat
    /// How far one half of the bottom edge dips while the other half rises.
    var ripple: CGFloat
}

/// Makes the notch wobble like jelly: it lags behind a drag moving sideways, and swings a few
/// times when the drag stops or turns.
///
/// The two springs swing at different speeds, so the edge waves instead of moving in one piece.
/// They are worked out here and not by SwiftUI, because it can't run several springs on one shape.
struct ShelfJelly: Equatable {
    static let still = ShelfJelly()

    private static let sway: CGFloat = 14
    private static let ripple: CGFloat = 7

    private var swaySpring = JellySpring(period: 0.24, damping: 0.3)
    private var rippleSpring = JellySpring(period: 0.18, damping: 0.25)

    /// `sway` and `ripple` are how hard the drag pulls on each, from -1 (left) to 1 (right).
    mutating func follow(sway: CGFloat, ripple: CGFloat, at time: TimeInterval) {
        // The edge trails the drag, so it leans the other way.
        swaySpring.retarget(to: -sway * Self.sway, at: time)
        rippleSpring.retarget(to: -ripple * Self.ripple, at: time)

        if swaySpring.isStill(at: time) && rippleSpring.isStill(at: time) {
            self = .still
        }
    }

    func wobble(at time: TimeInterval) -> ShelfWobble {
        ShelfWobble(sway: swaySpring.state(at: time).value, ripple: rippleSpring.state(at: time).value)
    }
}

/// A damped spring that can be read at any moment and sent to a new target mid-swing.
private struct JellySpring: Equatable {
    private let frequency: CGFloat
    private let damping: CGFloat

    private var target: CGFloat = 0
    private var value: CGFloat = 0
    private var velocity: CGFloat = 0
    private var startTime: TimeInterval = 0

    /// `period` is roughly how long one swing takes. A `damping` of 0 never stops, 1 doesn't swing at all.
    init(period: TimeInterval, damping: CGFloat) {
        self.frequency = 2 * .pi / period
        self.damping = damping
    }

    func state(at time: TimeInterval) -> (value: CGFloat, velocity: CGFloat) {
        let t = max(time - startTime, 0)
        let decay = damping * frequency
        let swing = frequency * (1 - damping * damping).squareRoot()
        let a = value - target
        let b = (velocity + decay * a) / swing
        let fade = exp(-decay * t), cosine = cos(swing * t), sine = sin(swing * t)

        return (
            target + fade * (a * cosine + b * sine),
            fade * ((b * swing - a * decay) * cosine - (a * swing + b * decay) * sine)
        )
    }

    mutating func retarget(to newTarget: CGFloat, at time: TimeInterval) {
        // Tiny changes would only cause redrawing, but it has to come to rest at exactly 0.
        guard abs(newTarget - target) > 0.2 || (newTarget == 0 && target != 0) else { return }
        (value, velocity) = state(at: time)
        target = newTarget
        startTime = time
    }

    func isStill(at time: TimeInterval) -> Bool {
        let (value, velocity) = state(at: time)
        return target == 0 && abs(value) < 0.1 && abs(velocity) < 2
    }
}

/// Works out how hard a drag pulls on the jelly from where it is over time.
struct DragSpeed {
    /// The sideways speed, in points per second, at which the pull is half as strong as it can get.
    private static let halfwaySpeed: CGFloat = 600

    private var last: (x: CGFloat, time: TimeInterval)?
    private var speed: CGFloat = 0
    /// Trails `speed` slightly, so the ripple comes after the sway.
    private var delayedSpeed: CGFloat = 0

    mutating func update(x: CGFloat, at time: TimeInterval) -> (sway: CGFloat, ripple: CGFloat) {
        guard let last, time > last.time else {
            self.last = (x, time)
            return (Self.pull(speed), Self.pull(delayedSpeed))
        }
        let elapsed = time - last.time
        self.last = (x, time)

        // Averaged over a few readings, since the pointer moves in uneven steps.
        speed += ((x - last.x) / elapsed - speed) * min(elapsed / 0.03, 1)
        delayedSpeed += (speed - delayedSpeed) * min(elapsed / 0.05, 1)
        return (Self.pull(speed), Self.pull(delayedSpeed))
    }

    private static func pull(_ speed: CGFloat) -> CGFloat {
        abs(speed) < 20 ? 0 : speed / (abs(speed) + halfwaySpeed)
    }
}
