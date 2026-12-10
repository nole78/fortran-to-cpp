! Demo za prezentaciju: obrada merenja sa senzora.
!
! Ulaz (stdin):
!   1. red: ime stanice (do 12 znakova, pod navodnicima)
!   2. red: broj merenja n (1..50)
!   zatim n redova, u svakom jedna realna vrednost (temperatura)
!   poslednji red: prag za upozorenje
!
! Program racuna statistiku, sortira merenja, pravi histogram,
! trazi najduzi rastuci niz, i na kraju radi malo celobrojne matematike
! (faktorijel, Fibonaci, prosti brojevi, NZD) nad brojem merenja.
! Nevazeci ulaz zavrsava program sa STOP 1 ili STOP 2.
program sensor_report
    implicit none
    integer, parameter :: max_n = 50
    integer, parameter :: bins = 5
    character(len=12) :: station
    integer :: n, i, run_start, run_len, alarms
    real :: t(max_n), sorted(max_n)
    real :: threshold, avg, sd, med, lo, hi
    integer :: hist(bins)
    logical :: has_alarm

    ! ---------- ucitavanje ----------
    read *, station
    read *, n
    if (n < 1 .or. n > max_n) then
        print *, 'Greska: broj merenja mora biti izmedju 1 i', max_n
        stop 1
    end if
    do i = 1, n
        read *, t(i)
    end do
    read *, threshold

    print *, '=== Stanica: ', station, ' ==='
    print *, 'Broj merenja:', n

    ! ---------- statistika ----------
    avg = mean(t, n)
    sd = stddev(t, n, avg)
    lo = t(1)
    hi = t(1)
    do i = 2, n
        lo = min(lo, t(i))
        hi = max(hi, t(i))
    end do
    print *, 'Prosek:      ', avg
    print *, 'Std. dev.:   ', sd
    print *, 'Min / max:   ', lo, hi
    print *, 'Raspon:      ', hi - lo

    ! ---------- sortiranje i medijana ----------
    do i = 1, n
        sorted(i) = t(i)
    end do
    call bubble_sort(sorted, n)
    med = median(sorted, n)
    print *, 'Sortirano:'
    call print_values(sorted, n)
    print *, 'Medijana:    ', med

    ! ---------- histogram ----------
    call histogram(t, n, lo, hi, hist, bins)
    print *, 'Histogram (', bins, ' korpi):'
    call print_histogram(hist, bins, lo, hi)

    ! ---------- upozorenja ----------
    alarms = 0
    has_alarm = .false.
    do i = 1, n
        if (t(i) > threshold) then
            alarms = alarms + 1
            has_alarm = .true.
            print *, '  UPOZORENJE: merenje', i, '=', t(i), '>', threshold
        end if
    end do
    if (.not. has_alarm) then
        print *, 'Nema merenja iznad praga', threshold
    else
        print *, 'Ukupno upozorenja:', alarms, ' (', 100.0 * real(alarms) / real(n), '% )'
    end if

    ! ---------- najduzi rastuci niz ----------
    call longest_rise(t, n, run_start, run_len)
    print *, 'Najduzi rastuci niz: od merenja', run_start, ', duzina', run_len

    ! ---------- celobrojna matematika nad n ----------
    print *, '--- Matematika nad n =', n, '---'
    if (n <= 12) then
        print *, 'n! =', factorial(n)
    else
        print *, 'n! ne staje u INTEGER, preskacem'
    end if
    print *, 'fib(n) =', fib(min(n, 40))
    print *, 'NZD(n, 36) =', gcd(n, 36)
    print *, '2**n mod 1000 =', mod(2**min(n, 30), 1000)
    call print_primes(n)
    call collatz(n)

    if (sd > 10.0) then
        print *, 'Merenja su previse rasuta, proveri senzor!'
        stop 2
    end if
    print *, 'Gotovo.'

contains

    real function mean(v, m)
        integer, intent(in) :: m
        real, intent(in) :: v(m)
        integer :: k
        real :: s
        s = 0.0
        do k = 1, m
            s = s + v(k)
        end do
        mean = s / real(m)
    end function mean

    real function stddev(v, m, mu)
        integer, intent(in) :: m
        real, intent(in) :: v(m), mu
        integer :: k
        real :: s
        s = 0.0
        do k = 1, m
            s = s + (v(k) - mu)**2
        end do
        stddev = sqrt(s / real(m))
    end function stddev

    real function median(v, m)
        integer, intent(in) :: m
        real, intent(in) :: v(m)
        if (mod(m, 2) == 1) then
            median = v(m / 2 + 1)
        else
            median = (v(m / 2) + v(m / 2 + 1)) / 2.0
        end if
    end function median

    subroutine bubble_sort(v, m)
        integer, intent(in) :: m
        real, intent(inout) :: v(m)
        integer :: a, b
        real :: tmp
        logical :: swapped
        do a = m - 1, 1, -1
            swapped = .false.
            do b = 1, a
                if (v(b) > v(b + 1)) then
                    tmp = v(b)
                    v(b) = v(b + 1)
                    v(b + 1) = tmp
                    swapped = .true.
                end if
            end do
            if (.not. swapped) exit
        end do
    end subroutine bubble_sort

    subroutine print_values(v, m)
        integer, intent(in) :: m
        real, intent(in) :: v(m)
        integer :: k
        do k = 1, m
            print *, '  ', k, v(k)
        end do
    end subroutine print_values

    subroutine histogram(v, m, vmin, vmax, h, nb)
        integer, intent(in) :: m, nb
        real, intent(in) :: v(m), vmin, vmax
        integer, intent(out) :: h(nb)
        integer :: k, idx
        real :: width
        do k = 1, nb
            h(k) = 0
        end do
        width = (vmax - vmin) / real(nb)
        do k = 1, m
            if (width <= 0.0) then
                idx = 1
            else
                idx = int((v(k) - vmin) / width) + 1
            end if
            if (idx > nb) idx = nb
            h(idx) = h(idx) + 1
        end do
    end subroutine histogram

    subroutine print_histogram(h, nb, vmin, vmax)
        integer, intent(in) :: nb
        integer, intent(in) :: h(nb)
        real, intent(in) :: vmin, vmax
        integer :: k, j
        real :: width
        character(len=1) :: bar
        width = (vmax - vmin) / real(nb)
        bar = '#'
        do k = 1, nb
            print *, '  [', vmin + real(k - 1) * width, ',', vmin + real(k) * width, ']:', h(k)
            do j = 1, h(k)
                print *, '     ', bar
            end do
        end do
    end subroutine print_histogram

    subroutine longest_rise(v, m, best_start, best_len)
        integer, intent(in) :: m
        real, intent(in) :: v(m)
        integer, intent(out) :: best_start, best_len
        integer :: k, cur_start, cur_len
        best_start = 1
        best_len = 1
        cur_start = 1
        cur_len = 1
        do k = 2, m
            if (v(k) > v(k - 1)) then
                cur_len = cur_len + 1
            else
                cur_start = k
                cur_len = 1
            end if
            if (cur_len > best_len) then
                best_len = cur_len
                best_start = cur_start
            end if
        end do
    end subroutine longest_rise

    recursive integer function factorial(k) result(f)
        integer, intent(in) :: k
        if (k <= 1) then
            f = 1
        else
            f = k * factorial(k - 1)
        end if
    end function factorial

    integer function fib(k)
        integer, intent(in) :: k
        integer :: a, b, c, j
        a = 0
        b = 1
        do j = 1, k
            c = a + b
            a = b
            b = c
        end do
        fib = a
    end function fib

    integer function gcd(x, y)
        integer, intent(in) :: x, y
        integer :: a, b, r
        a = abs(x)
        b = abs(y)
        do while (b /= 0)
            r = mod(a, b)
            a = b
            b = r
        end do
        gcd = a
    end function gcd

    logical function is_prime(k)
        integer, intent(in) :: k
        integer :: d
        is_prime = k >= 2
        d = 2
        do while (is_prime .and. d * d <= k)
            if (mod(k, d) == 0) is_prime = .false.
            d = d + 1
        end do
    end function is_prime

    subroutine print_primes(limit)
        integer, intent(in) :: limit
        integer :: k, cnt
        cnt = 0
        do k = 2, limit
            if (.not. is_prime(k)) cycle
            cnt = cnt + 1
            print *, '  prost:', k
        end do
        print *, 'Prostih brojeva do', limit, ':', cnt
    end subroutine print_primes

    subroutine collatz(start)
        integer, intent(in) :: start
        integer :: x, steps, peak
        x = start
        steps = 0
        peak = x
        do while (x /= 1)
            if (mod(x, 2) == 0) then
                x = x / 2
            else
                x = 3 * x + 1
            end if
            peak = max(peak, x)
            steps = steps + 1
        end do
        print *, 'Collatz(', start, '): koraka', steps, ', vrh', peak
    end subroutine collatz

end program sensor_report
