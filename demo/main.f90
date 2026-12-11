! Demo: kosi hitac.
!
! Ulaz (stdin), svaka vrednost u svom redu:
!   pocetna brzina v0 u m/s (> 0)
!   ugao izbacivanja u stepenima (izmedju 0 i 90)
!   broj tacaka putanje n (2..20)
!
! Program racuna domet, maksimalnu visinu i vreme leta, pa u nizove
! upisuje n tacaka putanje i ispisuje ih kao tabelu.
! Nevazeci ulaz zavrsava program sa STOP 1.
program projectile
    implicit none
    real, parameter :: g = 9.81
    real, parameter :: pi = 3.14159265
    integer, parameter :: max_n = 20
    real :: v0, angle_deg, angle, t_flight, dt, top
    real :: x(max_n), y(max_n)
    integer :: n, i

    read *, v0
    read *, angle_deg
    read *, n

    if (v0 <= 0.0 .or. angle_deg <= 0.0 .or. angle_deg >= 90.0 .or. n < 2 .or. n > max_n) then
        print *, 'Greska: neispravan ulaz'
        stop 1
    end if

    angle = to_radians(angle_deg)
    t_flight = flight_time(v0, angle)

    print *, 'Pocetna brzina [m/s]:', v0
    print *, 'Ugao [stepeni]:      ', angle_deg
    print *, 'Vreme leta [s]:      ', t_flight
    print *, 'Domet [m]:           ', range_of(v0, angle)
    print *, 'Maks. visina [m]:    ', max_height(v0, angle)

    ! tacke putanje u jednakim vremenskim razmacima
    dt = t_flight / real(n - 1)
    do i = 1, n
        call position(v0, angle, real(i - 1) * dt, x(i), y(i))
    end do

    print *, 'Putanja (i, t, x, y):'
    top = 0.0
    do i = 1, n
        print *, i, real(i - 1) * dt, x(i), y(i)
        top = max(top, y(i))
    end do

    print *, 'Najvisa tacka u tabeli [m]:', top
    print *, 'Brzina pri padu [m/s]:     ', impact_speed(v0, angle, t_flight)

contains

    real function to_radians(deg)
        real, intent(in) :: deg
        to_radians = deg * pi / 180.0
    end function to_radians

    real function flight_time(v, a)
        real, intent(in) :: v, a
        flight_time = 2.0 * v * sin(a) / g
    end function flight_time

    real function range_of(v, a)
        real, intent(in) :: v, a
        range_of = v**2 * sin(2.0 * a) / g
    end function range_of

    real function max_height(v, a)
        real, intent(in) :: v, a
        max_height = (v * sin(a))**2 / (2.0 * g)
    end function max_height

    ! polozaj u trenutku t; visina ne ide ispod nule zbog zaokruzivanja
    subroutine position(v, a, t, px, py)
        real, intent(in) :: v, a, t
        real, intent(out) :: px, py
        px = v * cos(a) * t
        py = max(0.0, v * sin(a) * t - g * t**2 / 2.0)
    end subroutine position

    real function impact_speed(v, a, t)
        real, intent(in) :: v, a, t
        real :: vx, vy
        vx = v * cos(a)
        vy = v * sin(a) - g * t
        impact_speed = sqrt(vx**2 + vy**2)
    end function impact_speed

end program projectile
