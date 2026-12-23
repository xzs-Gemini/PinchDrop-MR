// Each tracked hand must open and then close on its own. A hand that disappears
// and comes back already pinched has no opening sample to arm a press.
internal sealed class ScenePinchGate
{
    internal enum Contact { Untracked, Open, Between, Pinched }

    private const float OpenSeconds = .035f;
    private const float PressSeconds = .009f;
    private const float MaxSampleGap = .18f;
    private bool armed;
    private float openSince = -1f, pinchSince = -1f, lastSample = -1f;

    public static Contact Classify(bool? sdkPinched, float? tipDistance)
    {
        if (!tipDistance.HasValue)
            return sdkPinched == true ? Contact.Pinched : sdkPinched == false ? Contact.Open : Contact.Untracked;

        float distance = tipDistance.Value;
        if (distance <= .024f || (sdkPinched == true && distance <= .032f)) return Contact.Pinched;
        return distance >= .036f ? Contact.Open : Contact.Between;
    }

    public void Reset()
    {
        armed = false;
        openSince = pinchSince = lastSample = -1f;
    }

    public bool Sample(Contact contact, float now)
    {
        if (contact == Contact.Untracked)
        {
            Reset();
            return false;
        }
        if (lastSample >= 0 && now - lastSample > MaxSampleGap) Reset();
        lastSample = now;

        if (contact == Contact.Open)
        {
            pinchSince = -1f;
            if (openSince < 0) openSince = now;
            if (now - openSince >= OpenSeconds) armed = true;
            return false;
        }

        openSince = -1f;
        if (contact == Contact.Between)
        {
            pinchSince = -1f;
            return false;
        }
        if (!armed) return false;
        if (pinchSince < 0) pinchSince = now;
        if (now - pinchSince < PressSeconds) return false;
        armed = false;
        pinchSince = -1f;
        return true;
    }
}
